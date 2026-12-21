/* SPDX-License-Identifier: GPL-3.0-only
 * City renderer/PNG export extracted and adapted from Zeus QOL by Andre Hamon,
 * fixed upstream d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/cmod/mapcomp.c.
 * See the distribution's GPL-3.0 license and source notices. */
#ifndef ZEUS_CITY_PANORAMA_H
#define ZEUS_CITY_PANORAMA_H
typedef unsigned char CPU8;
typedef unsigned short CPU16;
typedef unsigned int CPU32;
#define CP_PATH_CAPACITY 260
#define CP_MEMORY_LIMIT (128u * 1024u * 1024u)
enum CPError {
    CP_OK = 0, CP_EMPTY = 1, CP_GEOMETRY = 2, CP_MEMORY = 3,
    CP_CREATE = 4, CP_WRITE = 5, CP_PIXEL_LAYOUT = 6, CP_NAME = 7,
    CP_NAME_EXHAUSTED = 8, CP_DRAW = 9, CP_API = 10
};
/* All callbacks are cdecl. The game adapter is responsible for calling Win32
 * stdcall APIs correctly. create_new uses CREATE_NEW and sets exists only for
 * ERROR_FILE_EXISTS/ERROR_ALREADY_EXISTS. finish always closes its own handle.
 * On abort (or failed commit/flush), finish marks THIS OPEN HANDLE for deletion
 * before closing it. Never close then delete by pathname. cleanup_failed must
 * report a failed deletion/close; success must FlushFileBuffers before close. */
typedef struct CPPlatform {
    void *(*allocate)(CPU32 bytes);
    void (*release)(void *allocation);
    int (*draw)(int camera_col, int camera_row, int map_base);
    void *(*create_new)(const CPU16 *path, int *exists);
    int (*write)(void *file, const void *bytes, CPU32 length);
    int (*finish)(void *file, int commit, int *cleanup_failed);
} CPPlatform;
typedef struct CPInput {
    CPPlatform platform;
    const CPU16 *directory;
    const CPU16 *name;
    CPU8 *framebuffer;
    CPU32 pitch, screen_width, screen_height, layout;
    int left, top, right, bottom;
    int world_x, world_y, width, height, columns, rows, map_base;
    CPU32 *hot[4];
} CPInput;
typedef struct CPResult {
    int code, cleanup_failed;
    CPU32 width, height, tiles_drawn;
    CPU16 path[CP_PATH_CAPACITY];
} CPResult;
/* Names and directories are UTF-16, independently of the game's text-input
 * encoding. Caller supplies a bounded, terminated name. .png is appended.
 * The wrapper invokes this only from the valid main-city draw hook, then draws
 * the original frame normally. This function restores all four temporary
 * fields and the original clipped framebuffer on every handled exit. */
int CityPanoramaExport(const CPInput *input, CPResult *result);
#endif
