/*
 * Blog：博客内容仓库助手（由后端随内容仓库模板下发，无需构建）。
 *   - 新建文章：填写标题与 slug，按 templates/新文章.md 生成文章（自动生成 id、date、created，默认草稿）
 *   - 检查当前文章：按与后端同步相同的规则检查 front matter
 *   - 发布当前文章 / 转为草稿：检查通过后修改 draft，并调用 Git 插件提交推送
 *   - 更新当前文章：检查通过后把 lastmod 改为当前时间，并提交推送
 *   - 修改 slug：旧 slug 自动加入 redirect_from，旧地址 301 到新地址
 *   - 在博客中打开：打开线上文章页（需在设置里填写博客地址）
 *   - 整理全部文章：草稿移到 posts/drafts/，已发布的移到 posts/<发布年份>/，并应用推荐的附件与链接设置
 *   - 状态栏：当前文章是草稿、定时还是公开；点击弹出以上操作
 *   - 未解决的 Git 冲突标记算错误（与同步一致）；启动时和推送前检查 Git 提交者身份，没有配置时提示设置方法
 * 目录约定：posts/drafts/ 里的文件一律是草稿；发布时移到年份文件夹；图片统一放 posts/assets/，链接只写文件名。
 * 校验规则需与后端 Blog.Modules.Content/Sync/PostDocumentParser.cs、FrontMatter.cs、ContentSyncEngine.cs 保持一致。
 */
const { Plugin, PluginSettingTab, Modal, Menu, Notice, Setting, TFile, normalizePath } = require('obsidian');

const POSTS_DIR = 'posts';
const DRAFTS_DIR = 'posts/drafts';
const ASSETS_DIR = 'posts/assets';
const YEAR_DIR_RE = /^posts\/\d{4}$/;
/** 推荐的仓库设置：图片统一放 posts/assets/、链接只写文件名（移动文章不会失效）、新笔记建在草稿文件夹 */
const RECOMMENDED_VAULT_CONFIG = {
  attachmentFolderPath: ASSETS_DIR,
  newLinkFormat: 'shortest',
  useMarkdownLinks: true,
  alwaysUpdateLinks: true,
  newFileLocation: 'folder',
  newFileFolderPath: DRAFTS_DIR,
};
const TEMPLATE_PATH = 'templates/新文章.md';
const GIT_PUSH_COMMAND = 'obsidian-git:push';
const DEFAULT_SETTINGS = { siteUrl: '', pushAfterPublish: true };
const DEFAULT_TEMPLATE = [
  '---',
  'id: {{id}}',
  'title: {{title}}',
  'slug: {{slug}}',
  'date: {{date}}',
  'created: {{date}}',
  'draft: true',
  'category:',
  'tags: []',
  'summary:',
  'cover:',
  '---',
  '',
  '在这里开始写正文。',
  '',
].join('\n');

const LIMITS = {
  title: 200, subtitle: 200, summary: 500, category: 60, tags: 30, tag: 40, slug: 120, redirects: 20,
  id: 64, url: 512, seoTitle: 200, seoDescription: 500, content: 200000,
};
const KNOWN_FIELDS = new Set([
  'id', 'title', 'slug', 'date', 'lastmod', 'created', 'draft', 'category', 'categories', 'tags', 'summary', 'description', 'subtitle',
  'cover', 'image', 'featured', 'noindex', 'seo_title', 'seo_description', 'og_image', 'canonical', 'redirect_from',
]);
const IGNORED_FIELDS = new Set(['aliases', 'cssclasses', 'cssclass', 'publish']);
const GUID_RE = /^(?:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|[0-9a-f]{32}|\{[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\}|\([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\))$/i;
// 与后端 FrontMatter.TryParseDate 一致：日期，或日期 + 时间（可带秒与 1-7 位小数），带时间时可带 Z / ±HH:mm / ±HHmm
const DATE_RE = /^(\d{4})-(\d{2})-(\d{2})(?:[T ](\d{2}):(\d{2})(?::(\d{2})(\.\d{1,7})?)?(Z|[+-]\d{2}:?\d{2})?)?$/;
const WIKI_EMBED_RE = /^!?\[\[([^[\]|#\r\n]+)(?:#[^[\]|\r\n]*)?(?:\|[^[\]\r\n]*)?\]\]$/;
const DEFAULT_OFFSET = '+08:00';

// ───────────── 规则（与后端一致） ─────────────

function isCjk(code) {
  return (code >= 0x4e00 && code <= 0x9fff) || (code >= 0x3400 && code <= 0x4dbf) || (code >= 0x3040 && code <= 0x30ff) || (code >= 0xac00 && code <= 0xd7af);
}

/** 按 UTF-16 单元逐个判断，与 .NET 的 char.IsLetterOrDigit 行为一致（扩展区汉字等代理对不算合法字符）。 */
function isLetterOrDigit(ch) {
  return /^[\p{L}\p{Nd}]$/u.test(ch);
}

function isValidSlug(slug) {
  if (typeof slug !== 'string' || slug.trim().length === 0 || slug.length > LIMITS.slug) return false;
  for (let i = 0; i < slug.length; i++) {
    const ch = slug[i];
    if (isLetterOrDigit(ch) || ch === '-' || ch === '_' || isCjk(slug.charCodeAt(i))) continue;
    return false;
  }
  return true;
}

/** 与后端 Slugs.FromTitle 一致；标题里没有可用字符时返回 null（后端会随机生成）。 */
function slugFromTitle(title) {
  let slug = '';
  const text = String(title).trim().toLowerCase();
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (isLetterOrDigit(ch) || isCjk(text.charCodeAt(i))) slug += ch;
    else if (slug.length > 0 && !slug.endsWith('-')) slug += '-';
  }
  slug = slug.replace(/^-+|-+$/g, '');
  if (slug.length > LIMITS.slug) slug = slug.slice(0, LIMITS.slug).replace(/^-+|-+$/g, '');
  return slug || null;
}

function uuid() {
  if (globalThis.crypto && typeof globalThis.crypto.randomUUID === 'function') return globalThis.crypto.randomUUID();
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    return (c === 'x' ? r : (r & 0x3) | 0x8).toString(16);
  });
}

const pad = (n) => String(n).padStart(2, '0');

function localIsoDate(d) {
  const offset = -d.getTimezoneOffset();
  const sign = offset >= 0 ? '+' : '-';
  const abs = Math.abs(offset);
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:00${sign}${pad(Math.floor(abs / 60))}:${pad(abs % 60)}`;
}

/** 精确到分钟是否相同（插件写入的时间都只到分钟）。 */
function sameMinute(a, b) {
  return !!a && !!b && Math.floor(a.getTime() / 60000) === Math.floor(b.getTime() / 60000);
}

function displayDate(d) {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** 与后端一致：不带时区的时间按东八区解析；日期不存在（如 2 月 30 日）视为格式错误。 */
function parseDate(value) {
  const m = DATE_RE.exec(String(value).trim());
  if (!m) return null;
  const [, y, mo, d, h = '00', mi = '00', s = '00', fraction = '', zone] = m;
  const day = new Date(Date.UTC(+y, +mo - 1, +d));
  if (day.getUTCFullYear() !== +y || day.getUTCMonth() !== +mo - 1 || day.getUTCDate() !== +d) return null;
  if (+h > 23 || +mi > 59 || +s > 59) return null;
  let offset = zone || DEFAULT_OFFSET;
  if (/^[+-]\d{4}$/.test(offset)) offset = `${offset.slice(0, 3)}:${offset.slice(3)}`;
  const ms = fraction ? fraction.slice(0, 4).padEnd(4, '0') : '.000';
  const date = new Date(`${y}-${mo}-${d}T${h}:${mi}:${s}${ms}${offset}`);
  return isNaN(date.getTime()) ? null : date;
}

function isHttpUrl(value) {
  try {
    const url = new URL(value);
    return (url.protocol === 'http:' || url.protocol === 'https:') && !!url.hostname;
  } catch {
    return false;
  }
}

function yamlString(text) {
  return JSON.stringify(text);
}

function safeFileName(title) {
  return title.replace(/[\\/:*?"<>|#^[\]]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 100) || '未命名文章';
}

function isInDrafts(path) {
  return path.toLowerCase().startsWith(DRAFTS_DIR + '/');
}

function folderOf(path) {
  const index = path.lastIndexOf('/');
  return index < 0 ? '' : path.slice(0, index);
}

/** 由插件管理位置的文件夹：posts/ 根目录、草稿文件夹、年份文件夹。其他自建文件夹里的文章不移动。 */
function isManagedFolder(folder) {
  return folder === POSTS_DIR || folder.toLowerCase() === DRAFTS_DIR || YEAR_DIR_RE.test(folder);
}

/** 从 fromFolder 到 toPath 的相对路径。 */
function relativePath(fromFolder, toPath) {
  const from = fromFolder ? fromFolder.split('/') : [];
  const to = toPath.split('/');
  let i = 0;
  while (i < from.length && i < to.length - 1 && from[i] === to[i]) i++;
  return [...Array(from.length - i).fill('..'), ...to.slice(i)].join('/');
}

/** folder 下的相对路径拼成仓库内路径，处理 . 与 ..；跳出仓库时返回 null。 */
function joinPath(folder, relative) {
  const segments = folder ? folder.split('/') : [];
  for (const segment of relative.split('/')) {
    if (segment === '' || segment === '.') continue;
    if (segment === '..') {
      if (!segments.length) return null;
      segments.pop();
    } else {
      segments.push(segment);
    }
  }
  return segments.join('/');
}

function encodeLinkPath(path) {
  return encodeURI(path).replace(/\(/g, '%28').replace(/\)/g, '%29');
}

/** 标签输入：逗号（中英文）分隔，去掉 #，去重。 */
function parseTags(text) {
  const seen = new Set();
  const tags = [];
  for (const raw of String(text || '').split(/[,，]/)) {
    const tag = raw.trim().replace(/^#+/, '');
    if (!tag || seen.has(tag.toLowerCase())) continue;
    seen.add(tag.toLowerCase());
    tags.push(tag);
  }
  return tags;
}

function isPostFile(file) {
  return file instanceof TFile && file.extension.toLowerCase() === 'md'
    && file.path.startsWith(POSTS_DIR + '/')
    && !file.path.split('/').some((seg) => seg.startsWith('_') || seg.toLowerCase() === 'assets');
}

/**
 * 未解决的 Git 冲突：代码块外先后出现以 <<<<<<< 与 >>>>>>> 开头的行时，返回前者的行号（从 1 开始），否则返回 null。
 * 单独的 ======= 是合法的 Markdown 标题下划线，代码块里的标记是文章内容，都不算。与后端 PostDocumentParser.FindConflictMarker 一致。
 */
function findConflictMarker(text) {
  const isMarker = (line, c) => line.startsWith(c.repeat(7)) && (line.length === 7 || line[7] === ' ');
  let start = null;
  let fence = '';
  const lines = text.split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i].replace(/\r$/, '');
    const trimmed = line.replace(/^ +/, '');
    if (line.length - trimmed.length <= 3 && (trimmed.startsWith('```') || trimmed.startsWith('~~~'))) {
      if (!fence) fence = trimmed[0];
      else if (trimmed[0] === fence) fence = '';
      continue;
    }
    if (fence) continue;
    if (isMarker(line, '<')) start ??= i + 1;
    else if (start !== null && isMarker(line, '>')) return start;
  }
  return null;
}

const conflictError = (line) => `第 ${line} 行起有未解决的 Git 冲突（<<<<<<< / ======= / >>>>>>> 标记）：保留需要的内容、删掉这些标记后再提交`;
const GIT_MISSING = '没有找到 git 命令：请先安装 Git（https://git-scm.com/downloads），然后重启 Obsidian';
const GIT_NO_IDENTITY = 'Git 还没有设置提交者身份，自动保存、发布都会提交失败。请在终端执行下面两行（换成你的名字和邮箱），然后重试：\n'
  + 'git config --global user.name "你的名字"\ngit config --global user.email "you@example.com"';

/** 读取 front matter 的方式与后端 FrontMatter 一致：文本、布尔、列表。 */
class FieldReader {
  constructor(fm, errors) {
    this.fm = fm;
    this.errors = errors;
  }

  isNull(key) {
    const v = this.fm[key];
    return v === undefined || v === null || (typeof v === 'string' && v.trim() === '');
  }

  text(key, max) {
    if (this.isNull(key)) return null;
    const v = this.fm[key];
    if (v instanceof Date) return isNaN(v.getTime()) ? String(v) : v.toISOString();
    if (typeof v === 'object') {
      this.errors.push(`${key}：必须是文本`);
      return null;
    }
    const text = String(v).trim();
    if (max && text.length > max) this.errors.push(`${key}：最多 ${max} 个字符`);
    return text;
  }

  bool(key) {
    const text = this.text(key);
    if (text === null) return false;
    const lower = text.toLowerCase();
    if (['true', 'yes', 'on'].includes(lower)) return true;
    if (['false', 'no', 'off'].includes(lower)) return false;
    this.errors.push(`${key}：必须是 true 或 false`);
    return false;
  }

  list(key) {
    if (this.fm[key] === undefined || this.fm[key] === null) return null;
    const v = this.fm[key];
    if (Array.isArray(v)) {
      const items = [];
      for (const item of v) {
        if (item === null || item === undefined) continue;
        if (typeof item === 'object') {
          this.errors.push(`${key}：列表里只能是文本`);
          return null;
        }
        if (String(item).trim()) items.push(String(item).trim());
      }
      return items;
    }
    if (typeof v === 'object') {
      this.errors.push(`${key}：必须是列表`);
      return null;
    }
    return String(v).trim() ? [String(v).trim()] : [];
  }
}

/** 规范化 redirect_from 里的一项：去掉结尾 /、开头 /post/，解码百分号编码。 */
function normalizeRedirect(raw) {
  let old = String(raw).trim().replace(/\/+$/, '');
  if (old.startsWith('/post/')) old = old.slice(6);
  try {
    return decodeURIComponent(old);
  } catch {
    return old;
  }
}

// ───────────── 对话框 ─────────────

class NewPostModal extends Modal {
  constructor(app, categories, onSubmit) {
    super(app);
    this.categories = categories;
    this.onSubmit = onSubmit;
    this.title = '';
    this.slug = '';
    this.slugTouched = false;
    this.category = '';
    this.tags = '';
  }

  onOpen() {
    const { contentEl } = this;
    contentEl.createEl('h3', { text: '新建文章' });

    let slugInput;
    new Setting(contentEl).setName('标题').addText((text) => {
      text.setPlaceholder('例如：用 Caddy 反代内网服务').onChange((value) => {
        this.title = value;
        if (!this.slugTouched && slugInput) {
          this.slug = slugFromTitle(value) || '';
          slugInput.setValue(this.slug);
        }
      });
      setTimeout(() => text.inputEl.focus(), 0);
    });

    new Setting(contentEl)
      .setName('slug')
      .setDesc('文章网址 /post/<slug>。建议用简短的英文，例如 caddy-intranet')
      .addText((text) => {
        slugInput = text;
        text.setPlaceholder('caddy-intranet').onChange((value) => {
          this.slug = value.trim();
          this.slugTouched = true;
        });
      });

    new Setting(contentEl)
      .setName('分类')
      .setDesc(this.categories.length ? `从已有分类中选择，或输入新分类（已有：${this.categories.slice(0, 8).join('、')}）` : '一篇文章一个分类，例如：编程')
      .addText((text) => {
        const listId = 'blog-category-options';
        const options = contentEl.createEl('datalist', { attr: { id: listId } });
        for (const category of this.categories) options.createEl('option', { attr: { value: category } });
        text.inputEl.setAttribute('list', listId);
        text.setPlaceholder(this.categories[0] || '编程').onChange((value) => (this.category = value.trim()));
      });

    new Setting(contentEl)
      .setName('标签')
      .setDesc('多个标签用逗号分隔')
      .addText((text) => text.setPlaceholder('例如：Caddy, 内网').onChange((value) => (this.tags = value)));

    new Setting(contentEl).addButton((button) => button.setButtonText('创建').setCta().onClick(() => this.submit()));
    contentEl.addEventListener('keydown', (evt) => {
      if (evt.key === 'Enter' && !evt.isComposing) {
        evt.preventDefault();
        this.submit();
      }
    });
  }

  submit() {
    const title = this.title.trim();
    const slug = this.slug.trim() || slugFromTitle(title) || '';
    const tags = parseTags(this.tags);
    if (!title) return new Notice('请填写标题');
    if (title.length > LIMITS.title) return new Notice(`标题最多 ${LIMITS.title} 个字符`);
    if (!isValidSlug(slug)) return new Notice('slug 只能包含字母、数字、中文、- 和 _，最多 120 个字符');
    if (this.category.length > LIMITS.category) return new Notice(`分类最多 ${LIMITS.category} 个字符`);
    if (tags.length > LIMITS.tags || tags.some((t) => t.length > LIMITS.tag)) return new Notice(`最多 ${LIMITS.tags} 个标签，每个最多 ${LIMITS.tag} 个字符`);
    this.close();
    this.onSubmit(title, slug, this.category, tags);
  }

  onClose() {
    this.contentEl.empty();
  }
}

/** 确认对话框：列出将要执行的操作。 */
class ConfirmModal extends Modal {
  constructor(app, title, lines, confirmText, onConfirm) {
    super(app);
    this.heading = title;
    this.lines = lines;
    this.confirmText = confirmText;
    this.onConfirm = onConfirm;
  }

  onOpen() {
    const { contentEl } = this;
    contentEl.createEl('h3', { text: this.heading });
    const list = contentEl.createEl('ul');
    for (const line of this.lines.slice(0, 30)) list.createEl('li', { text: line });
    if (this.lines.length > 30) contentEl.createEl('p', { text: `…共 ${this.lines.length} 项`, cls: 'setting-item-description' });
    new Setting(contentEl)
      .addButton((button) => button.setButtonText('取消').onClick(() => this.close()))
      .addButton((button) => button.setButtonText(this.confirmText).setCta().onClick(() => {
        this.close();
        this.onConfirm();
      }));
  }

  onClose() {
    this.contentEl.empty();
  }
}

class ChangeSlugModal extends Modal {
  constructor(app, current, keepOld, onSubmit) {
    super(app);
    this.current = current;
    this.slug = current || '';
    this.keepOld = keepOld;
    this.onSubmit = onSubmit;
  }

  onOpen() {
    const { contentEl } = this;
    contentEl.createEl('h3', { text: '修改 slug' });
    if (this.current) contentEl.createEl('p', { text: `当前网址：/post/${this.current}`, cls: 'setting-item-description' });

    new Setting(contentEl).setName('新的 slug').addText((text) => {
      text.setValue(this.slug).onChange((value) => (this.slug = value.trim()));
      setTimeout(() => {
        text.inputEl.focus();
        text.inputEl.select();
      }, 0);
    });

    if (this.current) {
      new Setting(contentEl)
        .setName('保留旧地址')
        .setDesc('把旧 slug 加入 redirect_from，访问旧地址会 301 到新地址。文章已经发布过时建议保留')
        .addToggle((toggle) => toggle.setValue(this.keepOld).onChange((value) => (this.keepOld = value)));
    }

    new Setting(contentEl).addButton((button) => button.setButtonText('修改').setCta().onClick(() => this.submit()));
    contentEl.addEventListener('keydown', (evt) => {
      if (evt.key === 'Enter' && !evt.isComposing) {
        evt.preventDefault();
        this.submit();
      }
    });
  }

  submit() {
    if (!isValidSlug(this.slug)) return new Notice('slug 只能包含字母、数字、中文、- 和 _，最多 120 个字符');
    if (this.slug === this.current) return this.close();
    this.close();
    this.onSubmit(this.slug, this.keepOld);
  }

  onClose() {
    this.contentEl.empty();
  }
}

class BlogSettingTab extends PluginSettingTab {
  constructor(app, plugin) {
    super(app, plugin);
    this.plugin = plugin;
  }

  display() {
    const { containerEl } = this;
    containerEl.empty();

    new Setting(containerEl)
      .setName('博客地址')
      .setDesc('用于「在博客中打开」，例如 https://blog.example.com')
      .addText((text) => text
        .setPlaceholder('https://blog.example.com')
        .setValue(this.plugin.settings.siteUrl)
        .onChange(async (value) => {
          this.plugin.settings.siteUrl = value.trim().replace(/\/+$/, '');
          await this.plugin.saveSettings();
        }));

    new Setting(containerEl)
      .setName('发布、更新、转为草稿后自动推送')
      .setDesc('调用 Git 插件的 Commit-and-sync（提交并推送）。关闭后需要手动推送才会生效')
      .addToggle((toggle) => toggle
        .setValue(this.plugin.settings.pushAfterPublish)
        .onChange(async (value) => {
          this.plugin.settings.pushAfterPublish = value;
          await this.plugin.saveSettings();
        }));
  }
}

// ───────────── 插件 ─────────────

module.exports = class BlogPlugin extends Plugin {
  async onload() {
    await this.loadSettings();
    this.addSettingTab(new BlogSettingTab(this.app, this));

    this.statusBar = this.addStatusBarItem();
    this.statusBar.addClass('mod-clickable');
    this.statusBar.setAttribute('aria-label', 'Blog：点击查看操作');
    this.registerDomEvent(this.statusBar, 'click', (evt) => this.showStatusMenu(evt));

    this.addCommand({ id: 'new-post', name: '新建文章', callback: () => this.newPost() });
    this.addPostCommand('check-post', '检查当前文章', (file) => this.checkPost(file));
    this.addPostCommand('publish-post', '发布当前文章', (file) => this.setDraft(file, false));
    this.addPostCommand('update-post', '更新当前文章', (file) => this.updatePost(file));
    this.addPostCommand('unpublish-post', '转为草稿（下线）', (file) => this.setDraft(file, true));
    this.addPostCommand('change-slug', '修改 slug（保留旧地址）', (file) => this.changeSlug(file));
    this.addPostCommand('open-in-blog', '在博客中打开', (file) => this.openInBlog(file));
    this.addCommand({ id: 'organize-posts', name: '整理全部文章（按状态移到 drafts / 年份文件夹）', callback: () => this.organizePosts() });

    this.registerEvent(this.app.workspace.on('file-open', () => this.updateStatus()));
    this.registerEvent(this.app.metadataCache.on('changed', (file) => {
      if (file === this.app.workspace.getActiveFile()) this.updateStatus();
    }));
    this.app.workspace.onLayoutReady(() => {
      this.updateStatus();
      this.warnGitProblem();
    });
  }

  async loadSettings() {
    this.settings = Object.assign({}, DEFAULT_SETTINGS, await this.loadData());
  }

  async saveSettings() {
    await this.saveData(this.settings);
  }

  /** 状态栏菜单：按文章当前状态列出可用的操作。 */
  showStatusMenu(evt) {
    const file = this.app.workspace.getActiveFile();
    if (!file || !isPostFile(file)) return;
    const post = this.currentPost;
    const menu = new Menu();
    menu.addItem((item) => item.setTitle('检查当前文章').setIcon('check-circle').onClick(() => this.checkPost(file)));
    if (!post || post.draft) {
      menu.addItem((item) => item.setTitle('发布当前文章').setIcon('upload').onClick(() => this.setDraft(file, false)));
    } else {
      menu.addItem((item) => item.setTitle('更新当前文章').setIcon('refresh-cw').onClick(() => this.updatePost(file)));
      menu.addItem((item) => item.setTitle('转为草稿（下线）').setIcon('eye-off').onClick(() => this.setDraft(file, true)));
    }
    menu.addSeparator();
    menu.addItem((item) => item.setTitle('修改 slug').setIcon('link').onClick(() => this.changeSlug(file)));
    menu.addItem((item) => item.setTitle('在博客中打开').setIcon('external-link').onClick(() => this.openInBlog(file)));
    menu.addSeparator();
    menu.addItem((item) => item.setTitle('整理全部文章').setIcon('folder-tree').onClick(() => this.organizePosts()));
    menu.showAtMouseEvent(evt);
  }

  addPostCommand(id, name, run) {
    this.addCommand({
      id,
      name,
      checkCallback: (checking) => {
        const file = this.app.workspace.getActiveFile();
        if (!file || !isPostFile(file)) return false;
        if (!checking) run(file);
        return true;
      },
    });
  }

  async newPost() {
    new NewPostModal(this.app, this.collectCategories(), async (title, slug, category, tags) => {
      const clash = this.collectClaims(null).slugs.get(slug);
      if (clash) new Notice(`注意：slug「${slug}」已被 ${clash.join('、')} 使用，请修改`, 8000);

      const templateFile = this.app.vault.getAbstractFileByPath(TEMPLATE_PATH);
      const template = templateFile instanceof TFile ? await this.app.vault.read(templateFile) : DEFAULT_TEMPLATE;
      const now = localIsoDate(new Date());
      const content = template
        .replaceAll('{{id}}', uuid())
        .replaceAll('{{title}}', yamlString(title))
        .replaceAll('{{slug}}', slug)
        .replaceAll('{{date}}', now);

      await this.ensureFolder(DRAFTS_DIR);
      const path = this.freePath(DRAFTS_DIR, safeFileName(title));
      const file = await this.app.vault.create(path, content);
      await this.app.fileManager.processFrontMatter(file, (fm) => {
        // 仓库里的模板是旧版本、没有 created 时补上
        if (!fm.created) fm.created = now;
        if (category) fm.category = category;
        if (tags.length) fm.tags = tags;
      });
      await this.app.workspace.getLeaf(false).openFile(file);
      new Notice(`已在 ${DRAFTS_DIR}/ 创建草稿。写完后执行「Blog: 发布当前文章」`);
    }).open();
  }

  /** 已有文章用过的分类，按使用次数排序。 */
  collectCategories() {
    const counts = new Map();
    for (const file of this.app.vault.getMarkdownFiles()) {
      if (!isPostFile(file)) continue;
      const fm = this.app.metadataCache.getFileCache(file)?.frontmatter;
      const category = fm ? new FieldReader(fm, []).text('category') : null;
      if (category) counts.set(category, (counts.get(category) || 0) + 1);
    }
    return [...counts.entries()].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])).map(([name]) => name);
  }

  async ensureFolder(folder) {
    let current = '';
    for (const segment of folder.split('/')) {
      current = current ? `${current}/${segment}` : segment;
      if (!this.app.vault.getAbstractFileByPath(current)) await this.app.vault.createFolder(current);
    }
  }

  /** 文件夹里不重名的路径：重名时加「 2」「 3」… */
  freePath(folder, baseName, exceptPath) {
    let path = normalizePath(`${folder}/${baseName}.md`);
    for (let i = 2; path !== exceptPath && this.app.vault.getAbstractFileByPath(path); i++) path = normalizePath(`${folder}/${baseName} ${i}.md`);
    return path;
  }

  /** 文章应在的文件夹：草稿 → posts/drafts；公开 / 定时 → posts/<发布年份>。已经在对的位置、或在自建文件夹里时返回 null。 */
  targetFolder(file, draft, date) {
    const folder = folderOf(file.path);
    if (!isManagedFolder(folder)) return null;
    const target = draft ? DRAFTS_DIR : `${POSTS_DIR}/${(date || new Date()).getFullYear()}`;
    return folder.toLowerCase() === target.toLowerCase() ? null : target;
  }

  /** 移动文章：先把相对链接改成移动后仍然有效的形式，再移动文件。返回新路径。 */
  async moveFile(file, folder) {
    await this.ensureFolder(folder);
    await this.relinkForMove(file, folder);
    const path = this.freePath(folder, file.basename, file.path);
    await this.app.fileManager.renameFile(file, path);
    return path;
  }

  /**
   * 改写文章里的仓库内链接：图片、文章在仓库里文件名唯一时只写文件名（放到哪个文件夹都有效），
   * 否则改为相对新位置的路径。[[wikilink]] 本来就按名称匹配，不用改。
   */
  async relinkForMove(file, newFolder) {
    // 直接扫描文件的最新内容（刚改过 front matter 时元数据缓存可能还没更新），跳过代码块与行内代码
    const content = await this.app.vault.read(file);
    const code = [];
    for (const m of content.matchAll(/^(```|~~~)[\s\S]*?^\1/gm)) code.push([m.index, m.index + m[0].length]);
    for (const m of content.matchAll(/`[^`\n]*`/g)) code.push([m.index, m.index + m[0].length]);
    const inCode = (index) => code.some(([start, end]) => index >= start && index < end);
    const next = content.replace(/(!?\[[^\]\n]*\]\()(<?)([^)>\s]+)(>?\))/g, (whole, head, open, target, tail, offset) => {
      if (inCode(offset)) return whole;
      const replacement = this.relinkTarget(file, newFolder, target);
      return replacement === null ? whole : `${head}${open}${replacement}${tail}`;
    });
    if (next !== content) await this.app.vault.modify(file, next);

    const fm = this.app.metadataCache.getFileCache(file)?.frontmatter || {};
    const fieldChanges = {};
    for (const key of ['cover', 'image', 'og_image']) {
      const value = fm[key];
      if (typeof value !== 'string' || !value.trim() || isHttpUrl(value) || WIKI_EMBED_RE.test(value.trim())) continue;
      const replacement = this.relinkTarget(file, newFolder, value.trim());
      if (replacement !== null) fieldChanges[key] = decodeURI(replacement);
    }
    if (Object.keys(fieldChanges).length) {
      await this.app.fileManager.processFrontMatter(file, (front) => Object.assign(front, fieldChanges));
    }
  }

  /** 单个链接移动后的写法；不需要改（外部地址、找不到目标、写法不变）时返回 null。 */
  relinkTarget(file, newFolder, raw) {
    if (/^[a-z][a-z0-9+.-]*:/i.test(raw) || raw.startsWith('#') || raw.startsWith('/')) return null;
    const cut = raw.search(/[?#]/);
    const pathPart = cut < 0 ? raw : raw.slice(0, cut);
    const suffix = cut < 0 ? '' : raw.slice(cut);
    let decoded;
    try {
      decoded = decodeURI(pathPart);
    } catch {
      return null;
    }
    const relative = joinPath(folderOf(file.path), decoded);
    const dest = (relative && this.app.vault.getAbstractFileByPath(relative))
      || this.app.vault.getAbstractFileByPath(normalizePath(decoded.replace(/^\/+/, '')))
      || this.app.metadataCache.getFirstLinkpathDest(decoded, file.path);
    if (!(dest instanceof TFile)) return null;
    const unique = this.app.vault.getFiles().filter((f) => f.name === dest.name).length === 1;
    const next = encodeLinkPath(unique ? dest.name : relativePath(newFolder, dest.path)) + suffix;
    return next === raw ? null : next;
  }

  /** 按状态整理全部文章，并应用推荐的附件与链接设置。 */
  async organizePosts() {
    const moves = [];
    for (const file of this.app.vault.getMarkdownFiles()) {
      if (!isPostFile(file)) continue;
      const fm = this.app.metadataCache.getFileCache(file)?.frontmatter;
      if (!fm) continue;
      const r = new FieldReader(fm, []);
      const draft = r.bool('draft') || isInDrafts(file.path);
      const date = parseDate(r.text('date') || '') || parseDate(r.text('created') || '') || new Date(file.stat?.ctime || Date.now());
      const target = this.targetFolder(file, draft, date);
      if (target) moves.push({ file, target });
    }
    const vault = this.app.vault;
    const configChanges = typeof vault.setConfig === 'function'
      ? Object.entries(RECOMMENDED_VAULT_CONFIG).filter(([key, value]) => vault.getConfig?.(key) !== value)
      : [];
    if (!moves.length && !configChanges.length) return new Notice('✓ 文章都已经在正确的位置');

    const lines = [
      ...moves.map((m) => `${m.file.path} → ${m.target}/`),
      ...configChanges.map(([key, value]) => `设置 ${key} = ${value}`),
    ];
    new ConfirmModal(this.app, `整理全部文章：移动 ${moves.length} 篇`, lines, '整理', async () => {
      for (const [key, value] of configChanges) vault.setConfig(key, value);
      let moved = 0;
      for (const { file, target } of moves) {
        try {
          await this.moveFile(file, target);
          moved++;
        } catch (e) {
          new Notice(`移动 ${file.path} 失败：${e.message}`, 10000);
        }
      }
      new Notice(`已整理 ${moved} 篇文章。确认无误后执行「Git: Commit-and-sync」推送`, 10000);
      this.updateStatus();
    }).open();
  }

  /** 全部文章占用的 slug（含 redirect_from）与 id，用于检查重复。 */
  collectClaims(exceptPath) {
    const slugs = new Map();
    const ids = new Map();
    const add = (map, key, path) => {
      if (!key) return;
      const list = map.get(key) || [];
      if (!list.includes(path)) list.push(path);
      map.set(key, list);
    };
    for (const file of this.app.vault.getMarkdownFiles()) {
      if (!isPostFile(file) || file.path === exceptPath) continue;
      const fm = this.app.metadataCache.getFileCache(file)?.frontmatter;
      if (!fm) continue;
      const reader = new FieldReader(fm, []);
      const title = reader.text('title');
      add(slugs, reader.text('slug') || (title ? slugFromTitle(title) : null), file.path);
      for (const old of reader.list('redirect_from') || []) add(slugs, normalizeRedirect(old), file.path);
      const id = reader.text('id');
      if (id && GUID_RE.test(id)) add(ids, id.replace(/[{}()-]/g, '').toLowerCase(), file.path);
    }
    return { slugs, ids };
  }

  /** 与同步时相同的检查。返回错误、提示与解析出的字段。 */
  async validate(file) {
    const errors = [];
    const warnings = [];
    const content = await this.app.vault.cachedRead(file);
    // 冲突标记先于 front matter 检查：冲突在属性里时 Obsidian 解析不出 front matter，只会误报「缺少 front matter」
    const conflictLine = findConflictMarker(content);
    if (conflictLine !== null) return { errors: [conflictError(conflictLine)], warnings, post: null, conflict: true };

    const cache = this.app.metadataCache.getFileCache(file);
    const fm = cache?.frontmatter;
    if (!fm) {
      // 与同步一致：空白文件不是文章，跳过
      if (!content.trim()) return { errors, warnings: ['空白文件，同步时会跳过'], post: null, blank: true };
      return { errors: ['缺少 front matter（文件开头用 --- 包起来的属性，至少需要 title）'], warnings, post: null };
    }

    const r = new FieldReader(fm, errors);
    for (const key of Object.keys(fm)) {
      if (!KNOWN_FIELDS.has(key) && !IGNORED_FIELDS.has(key)) warnings.push(`${key}：未知字段，同步时会忽略`);
    }

    const title = r.text('title', LIMITS.title);
    if (title === null) errors.push('title：必填');

    const idText = r.text('id', LIMITS.id);
    if (idText === null) warnings.push('id：未填写，改 slug 或文件名后评论和阅读量可能无法关联');
    else if (!GUID_RE.test(idText) || /^[{(]?[0-]+[)}]?$/.test(idText)) errors.push('id：必须是 UUID（例如 3f2c9a6e-1b7d-4c1e-9a52-6d0f8e2b4a17）');

    const slugText = r.text('slug', LIMITS.slug);
    const slug = slugText ?? (title ? slugFromTitle(title) : null);
    if (slugText !== null && !isValidSlug(slugText)) errors.push('slug：只能包含字母、数字、中文、- 和 _');
    else if (slugText === null && title) warnings.push(`slug：未填写，按标题生成为「${slug ?? '随机字符'}」，建议显式填写`);

    const dates = {};
    for (const key of ['date', 'lastmod', 'created']) {
      const text = r.text(key);
      if (text === null) continue;
      const parsed = parseDate(text);
      if (!parsed) errors.push(`${key}：日期格式不正确，例如 2026-09-16 10:00 或 2026-09-16T10:00:00+08:00`);
      dates[key] = parsed;
    }
    const date = dates.date ?? null;

    if (r.text('category', LIMITS.category) === null) {
      const categories = r.list('categories');
      if (categories && categories.length > 0) {
        if (categories.length > 1) warnings.push('categories：只支持一个分类，将使用第一个');
        if (categories[0].length > LIMITS.category) errors.push(`categories：分类最多 ${LIMITS.category} 个字符`);
      }
    }

    const tagList = r.list('tags') || [];
    const seen = new Set();
    const tags = [];
    for (const raw of tagList) {
      const tag = raw.replace(/^#+/, '');
      if (!tag || seen.has(tag.toLowerCase())) continue;
      seen.add(tag.toLowerCase());
      tags.push(tag);
    }
    if (tags.length > LIMITS.tags) errors.push(`tags：最多 ${LIMITS.tags} 个`);
    if (tags.some((t) => t.length > LIMITS.tag || t.includes(','))) errors.push(`tags：每个标签最多 ${LIMITS.tag} 个字符，且不能包含逗号`);

    if (r.text('summary', LIMITS.summary) === null) r.text('description', LIMITS.summary);
    r.text('subtitle', LIMITS.subtitle);
    r.text('seo_title', LIMITS.seoTitle);
    r.text('seo_description', LIMITS.seoDescription);

    const cover = r.text('cover', LIMITS.url) ?? r.text('image', LIMITS.url);
    this.checkImageField(file, 'cover', cover, errors);
    this.checkImageField(file, 'og_image', r.text('og_image', LIMITS.url), errors);

    const canonical = r.text('canonical', LIMITS.url);
    if (canonical !== null && !isHttpUrl(canonical)) errors.push('canonical：必须是 http(s) 地址');

    const redirects = [];
    for (const raw of r.list('redirect_from') || []) {
      const old = normalizeRedirect(raw);
      if (!isValidSlug(old)) errors.push(`redirect_from：「${raw}」不是合法的 slug`);
      else if (old !== slug && !redirects.includes(old)) redirects.push(old);
    }
    if (redirects.length > LIMITS.redirects) errors.push(`redirect_from：最多 ${LIMITS.redirects} 个`);

    const inDrafts = isInDrafts(file.path);
    const draft = r.bool('draft') || inDrafts;
    if (inDrafts && !r.isNull('draft') && !r.bool('draft')) warnings.push('draft：文件在 posts/drafts/ 里，按草稿处理；发布请用「发布当前文章」，会自动移到年份文件夹');
    r.bool('featured');
    r.bool('noindex');

    const bodyStart = cache.frontmatterPosition ? cache.frontmatterPosition.end.offset : 0;
    if (content.length - bodyStart > LIMITS.content) errors.push(`正文最多 ${LIMITS.content} 个字符`);

    // 全仓库唯一性
    const { slugs, ids } = this.collectClaims(file.path);
    for (const claimed of [slug, ...redirects]) {
      if (claimed && slugs.has(claimed)) errors.push(`${claimed === slug ? 'slug' : 'redirect_from'}：「${claimed}」已被 ${slugs.get(claimed).join('、')} 使用`);
    }
    const idKey = idText && GUID_RE.test(idText) ? idText.replace(/[{}()-]/g, '').toLowerCase() : null;
    if (idKey && ids.has(idKey)) errors.push(`id：与 ${ids.get(idKey).join('、')} 重复（复制文章后请重新生成 id）`);

    return { errors, warnings, post: { title, slug, draft, date, created: dates.created ?? null, lastmod: dates.lastmod ?? null, inDrafts } };
  }

  /** cover / og_image：http(s) 地址，或仓库内图片（相对当前文章、相对仓库根目录、唯一文件名、[[图片]]）。 */
  checkImageField(file, key, value, errors) {
    if (value === null || isHttpUrl(value)) return;
    const embed = WIKI_EMBED_RE.exec(value);
    const reference = embed ? embed[1].trim() : value;
    if (!embed && (value.startsWith('#') || value.startsWith('/') || /^[a-z][a-z0-9+.-]*:/i.test(value))) {
      errors.push(`${key}：只支持 http(s) 地址或仓库内图片`);
      return;
    }
    let clean = reference.split(/[?#]/)[0];
    try {
      clean = decodeURIComponent(clean);
    } catch {
      errors.push(`${key}：找不到图片 ${value}`);
      return;
    }
    const relative = joinPath(folderOf(file.path), clean);
    const target = (relative && this.app.vault.getAbstractFileByPath(relative))
      || this.app.vault.getAbstractFileByPath(normalizePath(clean.replace(/^\/+/, '')))
      || this.app.metadataCache.getFirstLinkpathDest(clean, file.path);
    if (!(target instanceof TFile)) errors.push(`${key}：找不到图片 ${value}`);
    else if (!/^(png|jpe?g|gif|webp|avif|svg|bmp|ico)$/i.test(target.extension)) errors.push(`${key}：${value} 不是支持的图片格式`);
  }

  async checkPost(file) {
    const { errors, warnings } = await this.validate(file);
    this.showResult(errors, warnings, '✓ 检查通过');
    return errors.length === 0;
  }

  showResult(errors, warnings, okText) {
    if (errors.length === 0 && warnings.length === 0) return new Notice(okText);
    const lines = [];
    if (errors.length) lines.push(`✗ ${errors.length} 个错误（推送后同步会失败）：`, ...errors.map((e) => `  · ${e}`));
    if (warnings.length) lines.push(`${errors.length ? '' : `${okText}，`}${warnings.length} 个提示：`, ...warnings.map((w) => `  · ${w}`));
    new Notice(lines.join('\n'), errors.length ? 15000 : 8000);
  }

  /** 发布（draft: false）或转为草稿（draft: true），然后按设置提交并推送。 */
  async setDraft(file, draft) {
    const { errors, warnings, post, blank, conflict } = await this.validate(file);
    if (blank) return new Notice('这是空白文件，不是文章。请用「Blog: 新建文章」创建，或先补上 front matter');
    // 转为草稿允许带着错误执行（让有问题的文章先下线），但有冲突标记时改属性、移动文件都会把冲突带进去
    if (conflict || (!draft && errors.length)) return this.showResult(errors, warnings, '');
    const now = new Date();
    let publishDate = post?.date || null;
    if (post && post.draft === draft) {
      new Notice(draft ? '这篇文章已经是草稿' : '这篇文章已经是发布状态');
    } else {
      await this.app.fileManager.processFrontMatter(file, (fm) => {
        fm.draft = draft;
        if (draft) return;
        // 发布时间：没填，或者还是「新建文章」时自动填的时间（date 与 created 相同，草稿写了几天才发布）→ 改为现在。
        // 没有 created 的旧文章、手动改过的发布时间、将来的时间（定时发布）一律保留，重新发布不会改掉原来的发布日期
        if (!post?.date || (post.date <= now && post.created && sameMinute(post.date, post.created))) {
          fm.date = localIsoDate(now);
          publishDate = now;
        }
      });
    }

    // 草稿放 posts/drafts/，发布的放 posts/<发布年份>/
    const target = this.targetFolder(file, draft, publishDate);
    let movedTo = null;
    if (target) {
      try {
        await this.moveFile(file, target);
        movedTo = target;
      } catch (e) {
        new Notice(`移动到 ${target}/ 失败：${e.message}`, 10000);
      }
    }

    let text;
    if (draft) text = '已转为草稿，推送后线上会下线这篇文章';
    else if (publishDate && publishDate.getTime() > Date.now()) text = `已设为发布，将在 ${displayDate(publishDate)} 定时上线`;
    else text = '已设为发布';
    if (movedTo) text += `，文件已移到 ${movedTo}/`;
    if (warnings.length && !draft) text += `（${warnings.length} 个提示，可执行「检查当前文章」查看）`;
    await this.push(text);
  }

  /** 修改已发布的文章：把 lastmod（最后修改时间）改为现在，然后提交推送。 */
  async updatePost(file) {
    const { errors, warnings, post, blank } = await this.validate(file);
    if (blank) return new Notice('这是空白文件，不是文章。请用「Blog: 新建文章」创建，或先补上 front matter');
    if (errors.length) return this.showResult(errors, warnings, '');

    const now = new Date();
    await this.app.fileManager.processFrontMatter(file, (fm) => {
      fm.lastmod = localIsoDate(now);
    });

    let text = post?.draft ? '已更新（这是草稿，线上仍不可见）' : `已更新，最后修改时间 ${displayDate(now)}`;
    if (warnings.length) text += `（${warnings.length} 个提示，可执行「检查当前文章」查看）`;
    await this.push(text);
  }

  /** 按设置调用 Git 插件提交并推送。 */
  async push(text) {
    if (!this.settings.pushAfterPublish) return new Notice(`${text}。记得推送才会生效`, 8000);
    if (!this.app.commands.findCommand(GIT_PUSH_COMMAND)) return new Notice(`${text}。没有找到 Git 插件，请手动提交并推送`, 10000);
    // 身份缺失时 Git 插件的报错是英文的 "Author identity unknown"，而文章已经改好、移好，看起来像已经发布
    const problem = await this.gitProblem();
    if (problem) return new Notice(`${text}，但没有推送，线上不会变化。\n${problem}`, 0);
    new Notice(`${text}，正在提交并推送…`, 6000);
    // 等 Obsidian 把 front matter 与文件移动写入磁盘后再提交
    setTimeout(() => this.app.commands.executeCommandById(GIT_PUSH_COMMAND), 800);
  }

  /** 在仓库目录运行 git，返回退出码（git 不存在时为 'ENOENT'）。移动端没有仓库路径和子进程，返回 null（由 Git 插件自己处理）。 */
  execGit(args) {
    const cwd = this.app.vault.adapter?.getBasePath?.();
    if (!cwd) return Promise.resolve(null);
    let execFile;
    try {
      ({ execFile } = require('child_process'));
    } catch {
      return Promise.resolve(null);
    }
    return new Promise((resolve) => execFile('git', args, { cwd, windowsHide: true, timeout: 10000 }, (err) => {
      if (!err) resolve(0);
      else resolve(err.killed ? null : err.code ?? 1);
    }));
  }

  /** 提交会失败的 Git 环境问题（没装 git、没有提交者身份）；没有问题或无法判断时返回 null。 */
  async gitProblem() {
    const code = await this.execGit(['var', 'GIT_COMMITTER_IDENT']);
    if (code === null || code === 0) return null;
    return code === 'ENOENT' ? GIT_MISSING : GIT_NO_IDENTITY;
  }

  /** 启动时检查一次：全新电脑上第一次打开仓库，自动保存会在后台静默失败。 */
  async warnGitProblem() {
    if (!this.app.commands.findCommand(GIT_PUSH_COMMAND)) return;
    const problem = await this.gitProblem();
    if (problem) new Notice(`Blog：${problem}`, 0);
  }

  async changeSlug(file) {
    const { post, errors, conflict } = await this.validate(file);
    if (conflict) return this.showResult(errors, [], '');
    const current = post && post.slug && isValidSlug(post.slug) ? post.slug : null;
    new ChangeSlugModal(this.app, current, !!post && !post.draft, async (slug, keepOld) => {
      const clash = this.collectClaims(file.path).slugs.get(slug);
      if (clash) return new Notice(`slug「${slug}」已被 ${clash.join('、')} 使用`, 8000);

      await this.app.fileManager.processFrontMatter(file, (fm) => {
        fm.slug = slug;
        const list = fm.redirect_from === undefined || fm.redirect_from === null
          ? []
          : (Array.isArray(fm.redirect_from) ? fm.redirect_from : [fm.redirect_from]).map(String);
        // 改回曾经用过的 slug 时，把它从旧地址里去掉
        const kept = list.filter((old) => normalizeRedirect(old) !== slug);
        if (keepOld && current && !kept.some((old) => normalizeRedirect(old) === current)) kept.push(current);
        if (kept.length) fm.redirect_from = kept;
        else delete fm.redirect_from;
      });
      new Notice(keepOld && current ? `已改为 /post/${slug}，旧地址 /post/${current} 会 301 到新地址` : `已改为 /post/${slug}`);
    }).open();
  }

  async openInBlog(file) {
    if (!isHttpUrl(this.settings.siteUrl)) {
      new Notice('请先在 设置 → Blog 里填写博客地址');
      this.app.setting?.open();
      this.app.setting?.openTabById(this.manifest.id);
      return;
    }
    const { post } = await this.validate(file);
    if (!post || !post.slug) return new Notice('这篇文章还没有 slug');
    if (post.draft) new Notice('这是草稿，线上还不可见');
    window.open(`${this.settings.siteUrl}/post/${encodeURIComponent(post.slug)}`);
  }

  async updateStatus() {
    const file = this.app.workspace.getActiveFile();
    if (!file || !isPostFile(file)) return this.statusBar.setText('');
    const { errors, post, blank, conflict } = await this.validate(file);
    if (file.path !== this.app.workspace.getActiveFile()?.path) return;
    this.currentPost = post;
    if (conflict) return this.statusBar.setText('⚠ 有未解决的 Git 冲突');
    if (blank) return this.statusBar.setText('空白文件（不会同步）');
    if (!post) return this.statusBar.setText('⚠ 缺少 front matter');
    if (errors.length) return this.statusBar.setText(`⚠ ${errors.length} 个错误`);
    if (post.draft) return this.statusBar.setText('📝 草稿');
    if (post.date && post.date.getTime() > Date.now()) return this.statusBar.setText(`⏰ 定时 ${displayDate(post.date)}`);
    this.statusBar.setText('🌐 公开');
  }
};
