using System;

namespace ZeusTweaker
{
    internal static class OverviewPagePresentation
    {
        internal static readonly string[] Paragraphs =
        {
            "开始前退出游戏，选择包含 Zeus.exe 的文件夹。",
            "调整开关、档位或数值后，点击“执行变更”应用设置。切换页面会保留待执行选择，关闭程序不保存。",
            "可导入或导出【修改与扩展】【自定义编辑】方案。导入后先比较差异，再加入待执行。",
            "如果执行失败可尝试以管理员身份运行或将本工具加入白名单后重试。"
        };
        internal static readonly string[] StepTitles =
        {
            "1  选择目录并检查", "2  调整目标设置", "3  执行变更"
        };

        internal static readonly string[] StepDescriptions =
        {
            "选择包含 Zeus.exe 的目录。\r\n检查当前版本和已生效状态。",
            "功能和数值先加入待执行修改。\r\n切换页面保留选择，尚不写入游戏文件。",
            "在底部点击执行变更。\r\n方案在总览导入或导出，恢复入口位于左下方。"
        };

        internal static int GuideHeight(int fontHeight)
        {
            return Scale(fontHeight, 172);
        }

        internal static int Scale(int fontHeight, int pixels)
        {
            return Math.Max(1, (int)Math.Ceiling(pixels * Math.Max(1, fontHeight) / 17.0));
        }
    }
}
