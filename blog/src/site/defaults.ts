import type { SiteInfoDto, SiteProfileDto } from '@/api/client'

/**
 * 站点信息的离线兜底：后端不可用、且本地没有缓存时使用。
 * 与后端 SiteProfileDefaults / 站点设置默认值保持一致；正常情况下所有内容都来自后台。
 */

export const DEFAULT_INFO: Pick<SiteInfoDto, 'siteTitle' | 'authorName' | 'siteDescription'> = {
  siteTitle: '博客',
  authorName: '站长',
  siteDescription: '记录技术学习、思考和生活。',
}

export const DEFAULT_PROFILE: SiteProfileDto = {
  avatarUrl: '/avatar.jpg',
  heroTitle: '写代码，也记下值得留下的想法。',
  heroSubtitle: '技术、阅读和偶尔的随想。',
  socialLinks: [
    { name: 'GitHub', url: 'https://github.com/', icon: 'github' },
    { name: 'Twitter / X', url: 'https://x.com/', icon: 'twitter' },
    { name: 'LinkedIn', url: 'https://linkedin.com/', icon: 'linkedin' },
    { name: 'Email', url: 'mailto:hi@example.com', icon: 'mail' },
  ],
  seriesTitle: '持续维护的系列',
  seriesSubtitle: '围绕一个主题慢慢写下去。',
  series: [
    { category: '随想', name: '随想', description: '生活与思考的碎片' },
    { category: '编程', name: '编程', description: '代码、设计与工具' },
    { category: '游戏', name: '游戏', description: '玩过、想过、写过' },
    { category: '杂谈', name: '杂谈', description: '其它一切' },
  ],
  aboutSubtitle: '关于我，也关于这个持续生长的小站。',
  footerNote: 'Powered by Vue',
  pages: [
    { key: 'posts', title: '文章', intro: '浏览全部文章，可搜索标题、描述、标签或分类。', seoDescription: '{site}的全部文章' },
    { key: 'categories', title: '系列', intro: '围绕长期关注的主题持续更新，也保留一些自由生长的随想。', seoDescription: '{site}的文章系列' },
    { key: 'tags', title: '标签', intro: '从关键词进入具体文章，也看看不同主题之间偶然形成的联系。', seoDescription: '{site}的文章标签' },
    { key: 'archives', title: '归档', intro: '按时间回看写下的内容，共 {count} 篇。', seoDescription: '{site}的文章归档' },
    { key: 'guestbook', title: '留言板', intro: '留下一句话，让远方的旅人知道你来过。', seoDescription: '在留言板上写下任何想说的，公开展示。' },
    { key: 'links', title: '友链', intro: '气味相投的朋友、持续带来灵感的站点，以及日常使用的工具。', seoDescription: '与本站气味相投的朋友、灵感来源与好用的工具。' },
    { key: 'not-found', title: '这里什么也没有', intro: '你访问的页面可能已经移动、被删除，或者从一开始就不存在。', seoDescription: '你访问的页面不存在或已经移动。' },
    { key: 'post-thanks', title: '感谢阅读 · Thanks for reading', intro: '如果你喜欢这篇文章，欢迎分享给朋友。', seoDescription: null },
    { key: 'maintenance', title: '暂时无法访问', intro: '本博客当前暂时无法访问，暂停时间尚未确定，也可能永久停止。文章、评论和留言服务现已不可用。', seoDescription: null },
  ],
  // 兜底只需要 HTML；正文与后端默认一致
  blocks: [
    {
      key: 'comment-guidelines',
      contentMd: '',
      contentHtml: '<ul><li>请保持友善、就事论事，不要进行人身攻击或使用侮辱性语言。</li><li>欢迎提出不同观点，但请用论据说话；避免无意义的复读与刷屏。</li><li>请勿发布广告、违法、色情、政治极端等任何形式的违规内容。</li><li>评论支持完整 Markdown 语法，编辑器内置 Write / Preview 标签实时预览。</li><li><strong>邮箱完全选填</strong>，仅站长可见，永远不会公开展示。</li><li>部分评论需要审核后才会公开；站长保留删除违规内容的权利。</li></ul>',
    },
    {
      key: 'guestbook-guidelines',
      contentMd: '',
      contentHtml: '<ul><li>留言完全公开展示，请保持友善与尊重，不发布广告、违法或敏感内容。</li><li>支持完整 <strong>Markdown</strong>，编辑器自带 Write / Preview 标签实时预览。</li><li><strong>邮箱完全选填</strong>，仅站长可见，永远不会公开展示。</li><li>站长保留对违规内容的删除权。</li></ul>',
    },
    {
      key: 'link-apply',
      contentMd: '',
      contentHtml: '<p>填写下面的字段提交申请，站长审核通过后会公开展示。申请前请确认：</p><ul><li>内容健康，无大量违法、广告或侵权内容。</li><li>站点可正常访问，且近 3 个月内仍在更新。</li><li>已在贵站添加本站友链。</li></ul>',
    },
    {
      key: 'post-license',
      contentMd: '',
      contentHtml: '<p>欢迎分享原文链接，也允许在注明作者与原文地址的前提下少量引用。<br>未经书面许可，禁止全文转载、搬运、洗稿、镜像采集、商业使用，以及将本站内容批量用于训练数据集。</p>',
    },
    { key: 'maintenance-contact', contentMd: '', contentHtml: '<p>如有紧急事项，可以通过以下方式联系我。</p>' },
  ],
  postsPerPage: 6,
}
