using Blog.Modules.Site.Contracts;

namespace Blog.Modules.Site;

/// <summary>
/// 站点资料的默认文案（首次启动写入；以后新增的键在读取时用这里补齐）。
/// 前台 blog/src/site/defaults.ts 保留一份相同的离线兜底。
/// </summary>
internal static class SiteProfileDefaults
{
    public static readonly IReadOnlyList<PageCopy> Pages =
    [
        new(SitePageKeys.Posts, "文章", "浏览全部文章，可搜索标题、描述、标签或分类。", "{site}的全部文章"),
        new(SitePageKeys.Categories, "系列", "围绕长期关注的主题持续更新，也保留一些自由生长的随想。", "{site}的文章系列"),
        new(SitePageKeys.Tags, "标签", "从关键词进入具体文章，也看看不同主题之间偶然形成的联系。", "{site}的文章标签"),
        new(SitePageKeys.Archives, "归档", "按时间回看写下的内容，共 {count} 篇。", "{site}的文章归档"),
        new(SitePageKeys.Guestbook, "留言板", "留下一句话，让远方的旅人知道你来过。", "在留言板上写下任何想说的，公开展示。"),
        new(SitePageKeys.Links, "友链", "气味相投的朋友、持续带来灵感的站点，以及日常使用的工具。", "与本站气味相投的朋友、灵感来源与好用的工具。"),
        new(SitePageKeys.NotFound, "这里什么也没有", "你访问的页面可能已经移动、被删除，或者从一开始就不存在。", "你访问的页面不存在或已经移动。"),
        new(SitePageKeys.PostThanks, "感谢阅读 · Thanks for reading", "如果你喜欢这篇文章，欢迎分享给朋友。", null),
        new(SitePageKeys.Maintenance, "暂时无法访问", "本博客当前暂时无法访问，暂停时间尚未确定，也可能永久停止。文章、评论和留言服务现已不可用。", null),
    ];

    public static readonly IReadOnlyList<TextBlockInput> Blocks =
    [
        new(SiteBlockKeys.CommentGuidelines, """
            - 请保持友善、就事论事，不要进行人身攻击或使用侮辱性语言。
            - 欢迎提出不同观点，但请用论据说话；避免无意义的复读与刷屏。
            - 请勿发布广告、违法、色情、政治极端等任何形式的违规内容。
            - 评论支持完整 Markdown 语法，编辑器内置 Write / Preview 标签实时预览。
            - **邮箱完全选填**，仅站长可见，永远不会公开展示。
            - 部分评论需要审核后才会公开；站长保留删除违规内容的权利。
            """),
        new(SiteBlockKeys.GuestbookGuidelines, """
            - 留言完全公开展示，请保持友善与尊重，不发布广告、违法或敏感内容。
            - 支持完整 **Markdown**，编辑器自带 Write / Preview 标签实时预览。
            - **邮箱完全选填**，仅站长可见，永远不会公开展示。
            - 站长保留对违规内容的删除权。
            """),
        new(SiteBlockKeys.LinkApply, """
            填写下面的字段提交申请，站长审核通过后会公开展示。申请前请确认：

            - 内容健康，无大量违法、广告或侵权内容。
            - 站点可正常访问，且近 3 个月内仍在更新。
            - 已在贵站添加本站友链。
            """),
        new(SiteBlockKeys.PostLicense, """
            欢迎分享原文链接，也允许在注明作者与原文地址的前提下少量引用。
            未经书面许可，禁止全文转载、搬运、洗稿、镜像采集、商业使用，以及将本站内容批量用于训练数据集。
            """),
        new(SiteBlockKeys.MaintenanceContact, "如有紧急事项，可以通过以下方式联系我。"),
    ];

    public const int PostsPerPage = 6;

    /// <summary>按已知键的顺序输出：已保存的优先，缺失的用默认值补齐，未知键丢弃。</summary>
    public static List<PageCopy> MergePages(IEnumerable<PageCopy> stored)
    {
        var map = stored.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last());
        return Pages.Select(d => map.GetValueOrDefault(d.Key) ?? d).ToList();
    }

    public static List<TextBlockInput> MergeBlocks(IEnumerable<TextBlockInput> stored)
    {
        var map = stored.GroupBy(b => b.Key).ToDictionary(g => g.Key, g => g.Last());
        return Blocks.Select(d => map.GetValueOrDefault(d.Key) ?? d).ToList();
    }
}
