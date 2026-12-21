/* SPDX-License-Identifier: GPL-3.0-only
 * PNG encoder and camera lattice algorithm derived from Zeus QOL by Andre Hamon,
 * fixed commit d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22, build/cmod/mapcomp.c.
 * Adaptations: bounded UTF-16 paths, exclusive output ownership, failure cleanup,
 * per-call memory, checked geometry and full temporary-state/framebuffer restore.
 * No scaling, resolution switching, world-map, or HD-resource dependency.
 */
#include "CityPanorama.h"
typedef CPU8 u8;
typedef CPU16 u16;
typedef CPU32 u32;
#define EX_RAW 131072
#define EX_Z 70000
typedef struct CPEncoder {
    const CPPlatform *platform;
    u32 ex_crc_tab[256], ex_crc_ready;
    u8 ex_rawb[EX_RAW + 8], ex_zb[EX_Z + 8], ex_bit_n;
    u32 ex_zpos, ex_bits, ex_adl_a, ex_adl_b, ex_head[65536], ex_rawpos;
    void *ex_f;
    int ex_err;
} CPEncoder;
static void mcopy(u8 *d, const u8 *s, u32 n) { while (n--) *d++ = *s++; }
static void mzero(void *d, u32 n) { u8 *p = (u8 *)d; while (n--) *p++ = 0; }
static const u16 lbase[29] = {3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258};
static const u16 lext[29] = {0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0};
static const u16 dbase[30] = {1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577};
static const u16 dext[30] = {0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13};

static u32 ex_crc(CPEncoder *s, u32 c, const u8 *p, u32 n) {
    if (!s->ex_crc_ready) {
        for (u32 i = 0; i < 256; i++) { u32 v = i; for (int k = 0; k < 8; k++) v = v & 1 ? 0xedb88320u ^ (v >> 1) : v >> 1; s->ex_crc_tab[i] = v; }
        s->ex_crc_ready = 1;
    }
    for (c = ~c; n--; ) c = s->ex_crc_tab[(c ^ *p++) & 255] ^ (c >> 8);
    return ~c;
}

static void ex_be(u8 *d, u32 v) { d[0] = (u8)(v >> 24); d[1] = (u8)(v >> 16); d[2] = (u8)(v >> 8); d[3] = (u8)v; }
static void ex_chunk(CPEncoder *s, const char *type, const u8 *data, u32 n) {
    u8 h[8], c[4]; u32 crc;
    if (s->ex_err) return;
    ex_be(h, n); mcopy(h + 4, (const u8 *)type, 4);
    crc = ex_crc(s, 0, h + 4, 4); if (n) crc = ex_crc(s, crc, data, n);
    ex_be(c, crc);
    if (!s->platform->write(s->ex_f, h, 8) || (n && !s->platform->write(s->ex_f, data, n)) || !s->platform->write(s->ex_f, c, 4)) s->ex_err = 5;
}
static void ex_zflush(CPEncoder *s) { if (s->ex_zpos) { ex_chunk(s, "IDAT", s->ex_zb, s->ex_zpos); s->ex_zpos = 0; } }
static void ex_zbyte(CPEncoder *s, u32 b) { if (s->ex_err) return; s->ex_zb[s->ex_zpos++] = (u8)b; if (s->ex_zpos >= EX_Z) ex_zflush(s); }
static void ex_put(CPEncoder *s, u32 v, u32 n) { s->ex_bits |= v << s->ex_bit_n; s->ex_bit_n += n; while (s->ex_bit_n >= 8) { ex_zbyte(s, s->ex_bits & 255); s->ex_bits >>= 8; s->ex_bit_n -= 8; } }
static void ex_huff(CPEncoder *s, u32 code, u32 n) { u32 r = 0; for (u32 i = 0; i < n; i++) r |= ((code >> i) & 1) << (n - 1 - i); ex_put(s, r, n); }   /* Huffman codes go out MSB first */
static void ex_lit(CPEncoder *s, u32 v) {
    if (v < 144) ex_huff(s, 0x30 + v, 8); else if (v < 256) ex_huff(s, 0x190 + v - 144, 9); else if (v < 280) ex_huff(s, v - 256, 7); else ex_huff(s, 0xc0 + v - 280, 8);
}
/* one fixed-Huffman deflate block of src[0..n) (LZ77 inside the block, 32 K window) */
static void ex_block(CPEncoder *s, const u8 *src, u32 n, u32 last) {
    ex_put(s, last, 1); ex_put(s, 1, 2);
    mzero(s->ex_head, sizeof s->ex_head);
    for (u32 i = 0; i < n; ) {
        u32 len = 0, dist = 0;
        if (i + 4 <= n) {
            u32 h = (((u32)src[i] << 16 | (u32)src[i + 1] << 8 | src[i + 2]) * 2654435761u) >> 16, c = s->ex_head[h];
            s->ex_head[h] = i + 1;
            if (c && i - (c - 1) <= 32768 && src[c - 1] == src[i] && src[c] == src[i + 1] && src[c + 1] == src[i + 2] && src[c + 2] == src[i + 3]) {
                u32 m = n - i > 258 ? 258 : n - i; len = 4; dist = i - (c - 1);
                while (len < m && src[c - 1 + len] == src[i + len]) len++;
            }
        }
        if (len) {
            u32 k = 28; while (lbase[k] > len) k--;
            ex_lit(s, 257 + k); if (lext[k]) ex_put(s, len - lbase[k], lext[k]);
            u32 d = 29; while (dbase[d] > dist) d--;
            ex_huff(s, d, 5); if (dext[d]) ex_put(s, dist - dbase[d], dext[d]);
            i += len;
        } else { ex_lit(s, src[i]); i++; }
    }
    ex_lit(s, 256);
}

static void ex_rawflush(CPEncoder *s, u32 last) {
    ex_block(s, s->ex_rawb, s->ex_rawpos, last); s->ex_rawpos = 0;
}
/* one PNG scanline: filter byte 1 (Sub) + the row's RGB bytes, into the deflate stream; adler32 over the raw bytes */
static void ex_row(CPEncoder *s, const u16 *px, u32 w, u32 f565) {
    if (s->ex_rawpos + 3 * w + 1 > EX_RAW) ex_rawflush(s, 0);
    u8 *o = s->ex_rawb + s->ex_rawpos, prev[3] = {0, 0, 0}; u32 n = 3 * w + 1;
    *o++ = 1;
    for (u32 x = 0; x < w; x++) {
        u32 p = px[x], r, g, b;
        if (f565) { r = p >> 11; g = (p >> 5) & 63; b = p & 31; r = r << 3 | r >> 2; g = g << 2 | g >> 4; }
        else { r = (p >> 10) & 31; g = (p >> 5) & 31; b = p & 31; r = r << 3 | r >> 2; g = g << 3 | g >> 2; }
        b = b << 3 | b >> 2;
        *o++ = (u8)(r - prev[0]); *o++ = (u8)(g - prev[1]); *o++ = (u8)(b - prev[2]);
        prev[0] = (u8)r; prev[1] = (u8)g; prev[2] = (u8)b;
    }
    for (u32 i = 0; i < n; i++) { s->ex_adl_a += s->ex_rawb[s->ex_rawpos + i]; if (s->ex_adl_a >= 65521) s->ex_adl_a -= 65521; s->ex_adl_b += s->ex_adl_a; if (s->ex_adl_b >= 65521) s->ex_adl_b -= 65521; }
    s->ex_rawpos += n;
}

static int cp_floor(int a, int b) { return a >= 0 ? a / b : -((-a + b - 1) / b); }
static u16 cp_upper(u16 c) { return c >= 'a' && c <= 'z' ? c - 'a' + 'A' : c; }
static int cp_name(const u16 *p) {
    u32 i, stem = 0;
    if (!p || !p[0]) return 0;
    for (i = 0; i < 120 && p[i]; ++i) {
        u16 c = p[i];
        if (c < 32 || c == 127 || c == '<' || c == '>' || c == ':' || c == '"' ||
            c == '/' || c == '\\' || c == '|' || c == '?' || c == '*') return 0;
        if (c >= 0xd800 && c <= 0xdbff) {
            if (i + 1 >= 120 || p[i + 1] < 0xdc00 || p[i + 1] > 0xdfff) return 0;
            ++i;
        } else if (c >= 0xdc00 && c <= 0xdfff) return 0;
    }
    if (i == 120 || !i || p[i - 1] == '.' || p[i - 1] == ' ') return 0;
    while (stem < i && p[stem] != '.') ++stem;
    /* Win32 normalizes spaces immediately before the extension; do not let
     * e.g. "CON .city" bypass the DOS device-name check. */
    while (stem && p[stem - 1] == ' ') --stem;
    if (stem == 3) {
        u16 a = cp_upper(p[0]), b = cp_upper(p[1]), c = cp_upper(p[2]);
        if ((a == 'C' && b == 'O' && c == 'N') || (a == 'P' && b == 'R' && c == 'N') ||
            (a == 'A' && b == 'U' && c == 'X') || (a == 'N' && b == 'U' && c == 'L')) return 0;
    }
    if (stem == 4 && ((p[3] >= '1' && p[3] <= '9') || p[3] == 0xb9 || p[3] == 0xb2 || p[3] == 0xb3)) {
        u16 a = cp_upper(p[0]), b = cp_upper(p[1]), c = cp_upper(p[2]);
        if ((a == 'C' && b == 'O' && c == 'M') || (a == 'L' && b == 'P' && c == 'T')) return 0;
    }
    return 1;
}
static int cp_path(const u16 *directory, const u16 *name, u32 index, u16 *out) {
    u32 pos = 0, i = 0;
    if (!directory || !directory[0]) return 0;
    while (directory[i] && pos < CP_PATH_CAPACITY - 1) out[pos++] = directory[i++];
    if (directory[i] || pos >= CP_PATH_CAPACITY - 1) return 0;
    if (out[pos - 1] != '\\' && out[pos - 1] != '/') out[pos++] = '\\';
    for (i = 0; name[i]; ++i) {
        if (pos >= CP_PATH_CAPACITY - 11) return 0;
        out[pos++] = name[i];
    }
    if (index > 1) {
        out[pos++] = ' '; out[pos++] = '(';
        if (index >= 10) out[pos++] = (u16)('0' + index / 10);
        out[pos++] = (u16)('0' + index % 10); out[pos++] = ')';
    }
    out[pos++] = '.'; out[pos++] = 'p'; out[pos++] = 'n'; out[pos++] = 'g'; out[pos] = 0;
    return 1;
}

int CityPanoramaExport(const CPInput *in, CPResult *out) {
    CPEncoder *s = 0;
    u16 *strip = 0, *saved = 0;
    void *file = 0;
    u32 i, bytes, framebytes, hot[4], tw, th;
    int error = CP_OK, touched = 0, dc, dr, cy, emitted, endx, endy;
    const CPPlatform *os;
    if (!out) return CP_API;
    mzero(out, (u32)sizeof *out);
    if (!in) { out->code = CP_API; return out->code; }
    os = &in->platform;
    if (!os->allocate || !os->release || !os->draw || !os->create_new || !os->write || !os->finish) {
        out->code = CP_API; return out->code;
    }
    if (in->layout != 0 && in->layout != 2) { out->code = CP_PIXEL_LAYOUT; return out->code; }
    if (in->width <= 0 || in->height <= 0) { out->code = CP_EMPTY; return out->code; }
    if (!in->framebuffer || !in->screen_width || !in->screen_height ||
        in->screen_width > 16384 || in->screen_height > 16384 ||
        in->pitch < in->screen_width * 2 || in->pitch > 65536 || (in->pitch & 1) ||
        in->left < 0 || in->top < 0 || in->right <= in->left || in->bottom <= in->top ||
        (u32)in->right > in->screen_width || (u32)in->bottom > in->screen_height ||
        in->width > 40000 || in->height > 40000 || in->columns < 3 || in->columns > 1024 ||
        in->rows < 6 || in->rows > 1024 || in->world_x < -1000000 || in->world_x > 1000000 ||
        in->world_y < -1000000 || in->world_y > 1000000) {
        out->code = CP_GEOMETRY; return out->code;
    }
    for (i = 0; i < 4; ++i) if (!in->hot[i]) { out->code = CP_API; return out->code; }
    tw = (u32)(in->right - in->left); th = (u32)(in->bottom - in->top);
    dc = in->columns - 1; dr = (in->rows - 2) & ~1;
    if ((u32)(60 * dc) > tw || (u32)(15 * dr) > th) { out->code = CP_GEOMETRY; return out->code; }
    /* Check quotients before multiplication; stay in 32-bit freestanding math. */
    if ((u32)in->width > CP_MEMORY_LIMIT / 2 / th || tw > CP_MEMORY_LIMIT / 2 / th) {
        out->code = CP_GEOMETRY; return out->code;
    }
    bytes = (u32)in->width * th * 2; framebytes = tw * th * 2;
    if (bytes > CP_MEMORY_LIMIT - framebytes || bytes + framebytes > CP_MEMORY_LIMIT - sizeof(CPEncoder)) {
        out->code = CP_GEOMETRY; return out->code;
    }
    if (!cp_name(in->name) || !cp_path(in->directory, in->name, 99, out->path)) {
        out->code = CP_NAME; return out->code;
    }
    out->width = (u32)in->width; out->height = (u32)in->height;
    s = (CPEncoder *)os->allocate((u32)sizeof *s);
    strip = (u16 *)os->allocate(bytes); saved = (u16 *)os->allocate(framebytes);
    if (!s || !strip || !saved) { error = CP_MEMORY; goto done; }
    mzero(s, (u32)sizeof *s); s->platform = os; s->ex_adl_a = 1;
    for (i = 1; i <= 99; ++i) {
        int exists = 0;
        cp_path(in->directory, in->name, i, out->path);
        file = os->create_new(out->path, &exists);
        if (file) break;
        if (!exists) { error = CP_CREATE; goto done; }
    }
    if (!file) { error = CP_NAME_EXHAUSTED; goto done; }
    s->ex_f = file;
    for (i = 0; i < 4; ++i) { hot[i] = *in->hot[i]; *in->hot[i] = 0; }
    for (i = 0; i < th; ++i)
        mcopy((u8 *)(saved + i * tw), in->framebuffer + ((u32)in->top + i) * in->pitch + (u32)in->left * 2, tw * 2);
    touched = 1;
    {
        static const u8 sig[8] = {0x89, 'P', 'N', 'G', 13, 10, 26, 10};
        u8 ih[13];
        if (!os->write(file, sig, 8)) s->ex_err = CP_WRITE;
        ex_be(ih, (u32)in->width); ex_be(ih + 4, (u32)in->height);
        ih[8] = 8; ih[9] = 2; ih[10] = 0; ih[11] = 0; ih[12] = 0;
        ex_chunk(s, "IHDR", ih, 13); ex_zbyte(s, 0x78); ex_zbyte(s, 0x01);
    }
    cy = cp_floor(in->world_y - 15, 15); cy -= cy & 1;
    emitted = in->world_y; endx = in->world_x + in->width; endy = in->world_y + in->height;
    while (emitted < endy && !s->ex_err) {
        int ytile = 15 * cy + 15, cx = cp_floor(in->world_x - in->left, 60), upto;
        for (; 60 * cx + in->left < endx && !s->ex_err; cx += dc) {
            int wx, x0, x1;
            for (i = 0; i < th; ++i)
                mzero(in->framebuffer + ((u32)in->top + i) * in->pitch + (u32)in->left * 2, tw * 2);
            if (!os->draw(cx, cy, in->map_base)) { s->ex_err = CP_DRAW; break; }
            ++out->tiles_drawn;
            wx = 60 * cx + in->left - in->world_x;
            x0 = wx < 0 ? -wx : 0; x1 = (int)tw;
            if (wx + x1 > in->width) x1 = in->width - wx;
            if (x1 <= x0) { s->ex_err = CP_GEOMETRY; break; }
            for (i = 0; i < th; ++i) {
                const u8 *src = in->framebuffer + ((u32)in->top + i) * in->pitch + (u32)(in->left + x0) * 2;
                u8 *dst = (u8 *)(strip + i * (u32)in->width + (u32)(wx + x0));
                mcopy(dst, src, (u32)(x1 - x0) * 2);
            }
        }
        upto = (cy + dr) * 15 + 15; if (upto > endy) upto = endy;
        for (; emitted < upto && !s->ex_err; ++emitted) {
            int sy = emitted - ytile;
            if (sy < 0 || (u32)sy >= th) { s->ex_err = CP_GEOMETRY; break; }
            ex_row(s, strip + (u32)sy * (u32)in->width, (u32)in->width, in->layout == 2);
        }
        cy += dr;
    }
    if (!s->ex_err) {
        u8 ad[4];
        ex_rawflush(s, 1);
        if (s->ex_bit_n) ex_zbyte(s, s->ex_bits & 255);
        ex_be(ad, s->ex_adl_b << 16 | s->ex_adl_a);
        for (i = 0; i < 4; ++i) ex_zbyte(s, ad[i]);
        ex_zflush(s); ex_chunk(s, "IEND", 0, 0);
    }
    error = s->ex_err;
done:
    if (touched) {
        for (i = 0; i < 4; ++i) *in->hot[i] = hot[i];
        for (i = 0; i < th; ++i)
            mcopy(in->framebuffer + ((u32)in->top + i) * in->pitch + (u32)in->left * 2, (const u8 *)(saved + i * tw), tw * 2);
    }
    if (file && !os->finish(file, error == CP_OK, &out->cleanup_failed) && error == CP_OK) error = CP_WRITE;
    if (saved) os->release(saved);
    if (strip) os->release(strip);
    if (s) os->release(s);
    out->code = error;
    return error;
}
