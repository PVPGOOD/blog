// Blog 插件测试：用模拟的 obsidian 模块加载 main.js，检查校验规则与各命令的行为。运行：npm test
const Module = require('module');
const path = require('path');
const assert = require('assert');

class TFile {
  constructor(p) {
    this.path = p;
    this.extension = p.split('.').pop();
    const dir = p.includes('/') ? p.slice(0, p.lastIndexOf('/')) : '/';
    this.parent = { path: dir };
    this.name = p.split('/').pop();
    this.basename = this.name.replace(/\.[^.]+$/, '');
    this.stat = { ctime: Date.now() };
  }
}
const notices = [];
const fake = {
  Plugin: class { constructor(app, manifest) { this.app = app; this.manifest = manifest; } },
  PluginSettingTab: class {},
  Modal: class { constructor(app) { this.app = app; } open() { fake.lastModal = this; } close() {} },
  Menu: class {
    constructor() { this.items = []; fake.lastMenu = this; }
    addItem(cb) { const item = { setTitle(t) { this.title = t; return this; }, setIcon() { return this; }, onClick(f) { this.run = f; return this; } }; cb(item); this.items.push(item); return this; }
    addSeparator() { return this; }
    showAtMouseEvent() {}
  },
  Notice: class { constructor(text) { notices.push(text); } },
  Setting: class {},
  TFile,
  normalizePath: (p) => p.replace(/\/+/g, '/').replace(/^\//, ''),
};
const origLoad = Module._load;
Module._load = function (request, ...rest) {
  if (request === 'obsidian') return fake;
  return origLoad.call(this, request, ...rest);
};

const PluginClass = require(process.argv[2] ? path.resolve(process.argv[2]) : path.join(__dirname, '..', 'main.js'));

const files = new Map(); // path -> { fm, content }
const folders = new Set();
const config = { newLinkFormat: 'relative', attachmentFolderPath: './assets' };
const executed = [];
const app = {
  vault: {
    getMarkdownFiles: () => [...files.keys()].filter((p) => p.endsWith('.md')).map((p) => new TFile(p)),
    getAbstractFileByPath: (p) => (files.has(p) ? new TFile(p) : folders.has(p) ? { path: p, children: [] } : null),
    cachedRead: async (f) => files.get(f.path).content || '',
    read: async (f) => files.get(f.path).content || '',
    modify: async (f, text) => { files.get(f.path).content = text; },
    create: async (p, content) => { files.set(p, { fm: {}, content }); return new TFile(p); },
    createFolder: async (p) => { folders.add(p); },
    getFiles: () => [...files.keys()].map((p) => new TFile(p)),
    getConfig: (k) => config[k],
    setConfig: (k, v) => { config[k] = v; },
  },
  metadataCache: {
    getFileCache: (f) => {
      const e = files.get(f.path);
      return e && e.fm ? { frontmatter: e.fm, frontmatterPosition: { end: { offset: 0 } } } : {};
    },
    getFirstLinkpathDest: (name) => {
      const hit = [...files.keys()].filter((p) => p.split('/').pop() === name);
      return hit.length ? new TFile(hit[0]) : null;
    },
  },
  fileManager: {
    processFrontMatter: async (f, fn) => fn(files.get(f.path).fm),
    renameFile: async (f, to) => { const e = files.get(f.path); files.delete(f.path); files.set(to, e); },
  },
  commands: { findCommand: (id) => id === 'obsidian-git:push', executeCommandById: (id) => executed.push(id) },
  workspace: { getActiveFile: () => null, getLeaf: () => ({ openFile: async () => {} }) },
};
const plugin = new PluginClass(app, { id: 'myblog' });
plugin.settings = { siteUrl: '', pushAfterPublish: true };

const ID = '3f2c9a6e-1b7d-4c1e-9a52-6d0f8e2b4a17';
const add = (p, fm, content) => files.set(p, { fm, content });
add('posts/other.md', { id: 'a0000000-0000-4000-8000-000000000001', title: 'Other', slug: 'taken', redirect_from: ['/post/old-taken/'] });
add('posts/assets/cover.png', null);
add('posts/sub/pic.webp', null);
add('posts/assets/readme.txt', null);

async function check(fm, expectErrors, label) {
  add('posts/t.md', fm);
  const { errors, warnings, post } = await plugin.validate(new TFile('posts/t.md'));
  const ok = expectErrors.length === errors.length && expectErrors.every((e, i) => errors[i].startsWith(e));
  if (!ok) {
    console.log(`✗ ${label}\n  期望: ${JSON.stringify(expectErrors)}\n  实际: ${JSON.stringify(errors)}`);
    process.exitCode = 1;
  } else {
    console.log(`✓ ${label}${warnings.length ? `  (提示: ${warnings.join(' | ')})` : ''}`);
  }
  return { errors, warnings, post };
}

(async () => {
  await check({ id: ID, title: '你好', slug: 'hello', date: '2026-09-16 10:00', draft: true }, [], '基本文章');
  await check({ title: 'Hello World!' }, [], '缺少 id / slug 只有提示');
  await check({ slug: 'x' }, ['title'], '缺少 title');
  await check({ title: 't', id: 'nope' }, ['id'], 'id 非 UUID');
  await check({ title: 't', id: '00000000-0000-0000-0000-000000000000' }, ['id'], 'id 全零');
  await check({ title: 't', id: '3F2C9A6E1B7D4C1E9A526D0F8E2B4A17' }, [], 'id 无连字符也接受');
  await check({ title: 't', slug: 'a b' }, ['slug'], 'slug 有空格');
  await check({ title: 't', slug: '中文-slug_1' }, [], 'slug 中文');
  await check({ title: 't', slug: 'taken' }, ['slug'], 'slug 与其他文章重复');
  await check({ title: 't', slug: 'old-taken' }, ['slug'], 'slug 与其他文章的旧地址重复');
  await check({ title: 'Taken' }, ['slug'], '按标题生成的 slug 重复');
  await check({ title: 't', redirect_from: ['/post/hello/', 'a%20b'] }, ['redirect_from'], 'redirect_from 规范化后非法');
  await check({ title: 't', slug: 'mine', redirect_from: 'mine' }, [], 'redirect_from 等于自身 slug 忽略');
  await check({ title: 't', id: 'a0000000-0000-4000-8000-000000000001' }, ['id'], 'id 重复');
  for (const [d, ok] of [
    ['2026-09-16', true], ['2026-09-16 10:00', true], ['2026-09-16T10:00:00+08:00', true], ['2026-09-16T10:00:00+0800', true],
    ['2026-09-16T10:00Z', true], ['2026-09-16T10:00:00.1234567Z', true], ['2026-09-16T10:00:00.12345678Z', false],
    ['2026-09-16T10:00:00+08', false], ['2026-09-16T10:00:00z', false], ['2026-9-6', false], ['2026-02-30', false],
    ['2026-09-16T9:00', false], ['2026-09-16T24:00', false], ['2026-09-16Z', false],
  ]) await check({ title: 't', date: d }, ok ? [] : ['date'], `date ${d}`);
  await check({ title: 't', draft: 'yes', featured: 'off', noindex: false }, [], '布尔 yes/off');
  await check({ title: 't', draft: 'maybe' }, ['draft'], '布尔非法');
  await check({ title: 't', tags: ['#a', 'A', 'b'] }, [], '标签去 # 去重');
  await check({ title: 't', tags: Array.from({ length: 31 }, (_, i) => `t${i}`).concat(['#t0']) }, ['tags'], '标签超过 30 个');
  await check({ title: 't', tags: ['a,b'] }, ['tags'], '标签含逗号');
  await check({ title: 't', tags: [{ x: 1 }] }, ['tags'], '标签不是文本');
  await check({ title: { a: 1 } }, ['title', 'title'], 'title 不是文本');
  await check({ title: 't', categories: ['a', 'b'] }, [], 'categories 多个只提示');
  await check({ title: 't', cover: 'assets/cover.png' }, [], 'cover 相对路径');
  await check({ title: 't', cover: '[[cover.png]]' }, [], 'cover wiki 嵌入');
  await check({ title: 't', cover: 'posts/sub/pic.webp' }, [], 'cover 相对仓库根目录');
  await check({ title: 't', image: 'http://cdn.example/a.png' }, [], 'image http 地址');
  await check({ title: 't', cover: '/media/x.png' }, ['cover'], 'cover 站内绝对路径');
  await check({ title: 't', og_image: 'assets/missing.png' }, ['og_image'], 'og_image 不存在');
  await check({ title: 't', og_image: 'assets/readme.txt' }, ['og_image'], 'og_image 不是图片');
  await check({ title: 't', canonical: 'ftp://x' }, ['canonical'], 'canonical 非 http');
  await check({ title: 't', seo_title: 'x'.repeat(201) }, ['seo_title'], 'seo_title 过长');
  await check({ title: 't', date: new Date('2026-09-16T02:00:00Z') }, [], 'Date 对象');

  // 发布：有错误时不修改
  add('posts/legacy/p.md', { title: 't', slug: 'taken', draft: true });
  await plugin.setDraft(new TFile('posts/legacy/p.md'), false);
  assert.strictEqual(files.get('posts/legacy/p.md').fm.draft, true);
  assert.strictEqual(executed.length, 0);

  // 发布：成功后改 draft 并推送
  add('posts/legacy/p.md', { title: 't', slug: 'ok-post', draft: true, date: '2099-01-01 08:00' });
  await plugin.setDraft(new TFile('posts/legacy/p.md'), false);
  assert.strictEqual(files.get('posts/legacy/p.md').fm.draft, false);
  await new Promise((r) => setTimeout(r, 900));
  assert.deepStrictEqual(executed, ['obsidian-git:push']);
  assert.ok(notices.some((n) => n.includes('定时上线')), '定时发布提示');

  // 修改 slug：旧 slug 加入 redirect_from；改回旧 slug 时移除
  await plugin.changeSlug(new TFile('posts/legacy/p.md'));
  assert.strictEqual(fake.lastModal.keepOld, true);
  await fake.lastModal.onSubmit('new-post', true);
  assert.strictEqual(files.get('posts/legacy/p.md').fm.slug, 'new-post');
  assert.deepStrictEqual(files.get('posts/legacy/p.md').fm.redirect_from, ['ok-post']);
  await plugin.changeSlug(new TFile('posts/legacy/p.md'));
  await fake.lastModal.onSubmit('ok-post', true);
  assert.deepStrictEqual(files.get('posts/legacy/p.md').fm.redirect_from, ['new-post']);
  await plugin.changeSlug(new TFile('posts/legacy/p.md'));
  await fake.lastModal.onSubmit('taken', true);
  assert.strictEqual(files.get('posts/legacy/p.md').fm.slug, 'ok-post', '重复 slug 不修改');

  // ── 1.2.0：created / lastmod / 更新 / 状态栏菜单 ──
  await check({ title: 't', created: '2026-02-30' }, ['created'], 'created 日期非法');
  const minuteNow = () => Math.floor(Date.now() / 60000);
  const minuteOf = (s) => Math.floor(new Date(s).getTime() / 60000);

  // 草稿写了几天才发布：date 还是创建时间 → 改为现在，created 保留
  add('posts/legacy/d1.md', { title: 'd1', slug: 'd1', draft: true, date: '2026-01-01 08:00', created: '2026-01-01 08:00' });
  await plugin.setDraft(new TFile('posts/legacy/d1.md'), false);
  let fm = files.get('posts/legacy/d1.md').fm;
  assert.ok(Math.abs(minuteOf(fm.date) - minuteNow()) <= 1, `发布时 date 改为现在：${fm.date}`);
  assert.strictEqual(fm.created, '2026-01-01 08:00');

  // 手动写了过去的发布时间（导入旧文章）：保留
  add('posts/legacy/d2.md', { title: 'd2', slug: 'd2', draft: true, date: '2020-05-01 10:00', created: '2026-01-01 08:00' });
  await plugin.setDraft(new TFile('posts/legacy/d2.md'), false);
  assert.strictEqual(files.get('posts/legacy/d2.md').fm.date, '2020-05-01 10:00');

  // 将来的时间（定时发布）：保留；不补 created
  add('posts/legacy/d3.md', { title: 'd3', slug: 'd3', draft: true, date: '2099-01-01 08:00' });
  await plugin.setDraft(new TFile('posts/legacy/d3.md'), false);
  fm = files.get('posts/legacy/d3.md').fm;
  assert.strictEqual(fm.date, '2099-01-01 08:00');
  assert.strictEqual(fm.created, undefined);

  // 撤回后重新发布、没有 created 的旧文章：保留原来的发布时间
  add('posts/legacy/old.md', { title: 'old', slug: 'old-1', draft: true, date: '2026-09-12T21:00:00+08:00' });
  await plugin.setDraft(new TFile('posts/legacy/old.md'), false);
  assert.strictEqual(files.get('posts/legacy/old.md').fm.date, '2026-09-12T21:00:00+08:00');
  await plugin.updatePost(new TFile('posts/legacy/old.md'));
  assert.strictEqual(files.get('posts/legacy/old.md').fm.created, undefined, '更新不补 created');

  // 更新文章：lastmod 改为现在并推送；有错误时不改
  await new Promise((r) => setTimeout(r, 900));
  executed.length = 0;
  add('posts/legacy/u1.md', { title: 'u1', slug: 'u1', draft: false, date: '2026-01-01 08:00', created: '2026-01-01 08:00' });
  await plugin.updatePost(new TFile('posts/legacy/u1.md'));
  fm = files.get('posts/legacy/u1.md').fm;
  assert.ok(Math.abs(minuteOf(fm.lastmod) - minuteNow()) <= 1, `lastmod：${fm.lastmod}`);
  await new Promise((r) => setTimeout(r, 900));
  assert.deepStrictEqual(executed, ['obsidian-git:push']);
  add('posts/legacy/u2.md', { title: 'u2', slug: 'taken', draft: false });
  await plugin.updatePost(new TFile('posts/legacy/u2.md'));
  assert.strictEqual(files.get('posts/legacy/u2.md').fm.lastmod, undefined);

  // 状态栏菜单：草稿显示「发布」，公开文章显示「更新」「转为草稿」
  app.workspace.getActiveFile = () => new TFile('posts/legacy/u1.md');
  plugin.statusBar = { setText() {} };
  await plugin.updateStatus();
  plugin.showStatusMenu({});
  assert.deepStrictEqual(fake.lastMenu.items.map((i) => i.title), ['检查当前文章', '更新当前文章', '转为草稿（下线）', '修改 slug', '在博客中打开', '整理全部文章']);
  add('posts/legacy/dd.md', { title: 'dd', slug: 'dd', draft: true });
  app.workspace.getActiveFile = () => new TFile('posts/legacy/dd.md');
  await plugin.updateStatus();
  plugin.showStatusMenu({});
  assert.deepStrictEqual(fake.lastMenu.items.map((i) => i.title), ['检查当前文章', '发布当前文章', '修改 slug', '在博客中打开', '整理全部文章']);

  // 空白文件：提示跳过，不报错；发布 / 更新命令不写入属性
  add('posts/blank.md', null, ' \n\n');
  const blankResult = await plugin.validate(new TFile('posts/blank.md'));
  assert.deepStrictEqual([blankResult.errors, blankResult.blank], [[], true]);
  add('posts/nofm.md', null, '正文但没有属性');
  assert.strictEqual((await plugin.validate(new TFile('posts/nofm.md'))).errors.length, 1);
  await plugin.setDraft(new TFile('posts/blank.md'), false);
  await plugin.updatePost(new TFile('posts/blank.md'));
  assert.strictEqual(files.get('posts/blank.md').fm, null);

  // ── 1.3.0：目录结构 ──
  const year = new Date().getFullYear();
  await new Promise((r) => setTimeout(r, 900));
  add('posts/drafts/w.md', { title: 'w', slug: 'w-1', draft: false });
  const inDraft = await plugin.validate(new TFile('posts/drafts/w.md'));
  assert.strictEqual(inDraft.post.draft, true);
  assert.ok(inDraft.warnings.some((w) => w.startsWith('draft：')), '草稿文件夹里写 draft: false 有提示');

  // 从草稿发布：移到年份文件夹，链接改为只写文件名，代码里的不动
  add('posts/2025/linked.md', { title: 'l', slug: 'linked-1' }, '');
  add('posts/drafts/pub.md', { title: 'pub', slug: 'pub-1', draft: true, cover: '../assets/cover.png' },
    '---\ntitle: pub\n---\n![](../assets/cover.png) 与 [其他](../2025/linked.md) 与 [外链](https://a.example/x.png) `![](../assets/cover.png)`\n\n```\n![](../assets/cover.png)\n```\n');
  await plugin.setDraft(new TFile('posts/drafts/pub.md'), false);
  assert.ok(files.has(`posts/${year}/pub.md`) && !files.has('posts/drafts/pub.md'), '发布后移到年份文件夹');
  const moved = files.get(`posts/${year}/pub.md`);
  assert.ok(moved.content.includes('![](cover.png) 与 [其他](linked.md) 与 [外链](https://a.example/x.png)'), moved.content);
  assert.strictEqual((moved.content.match(/\.\.\/assets\/cover\.png/g) || []).length, 2, '代码里的链接不改');
  assert.strictEqual(moved.fm.cover, 'cover.png');
  assert.strictEqual(moved.fm.draft, false);
  assert.ok(notices.some((n) => n.includes(`文件已移到 posts/${year}/`)));

  // 文件名不唯一时用相对路径
  add('posts/2024/dup.png', null);
  add('posts/2023/dup.png', null);
  add('posts/drafts/rel.md', { title: 'rel', slug: 'rel-1', draft: true }, '![](../2024/dup.png)');
  await plugin.setDraft(new TFile('posts/drafts/rel.md'), false);
  assert.ok(files.get(`posts/${year}/rel.md`).content.includes('![](../2024/dup.png)'));

  // 撤回：移回草稿文件夹；自建文件夹里的文章不移动
  add(`posts/${year}/back.md`, { title: 'b', slug: 'back-1', draft: false, date: '2026-01-01 08:00', created: '2026-01-01 08:00' }, '正文');
  await plugin.setDraft(new TFile(`posts/${year}/back.md`), true);
  assert.ok(files.has('posts/drafts/back.md'), '撤回后移回 drafts');
  add('posts/series/s.md', { title: 's', slug: 'series-1', draft: true }, '');
  await plugin.setDraft(new TFile('posts/series/s.md'), false);
  assert.ok(files.has('posts/series/s.md'), '自建文件夹不移动');

  // 整理全部文章
  add('posts/root-pub.md', { title: 'r', slug: 'root-1', draft: false, date: '2024-05-01 10:00' }, '');
  add('posts/2024/root-draft.md', { title: 'rd', slug: 'root-2', draft: true }, '');
  await plugin.organizePosts();
  const confirm = fake.lastModal;
  assert.ok(confirm.lines.includes('posts/root-pub.md → posts/2024/'), confirm.lines.join('\n'));
  assert.ok(confirm.lines.includes('设置 newLinkFormat = shortest'));
  await confirm.onConfirm();
  assert.ok(files.has('posts/2024/root-pub.md') && files.has('posts/drafts/root-draft.md'));
  assert.strictEqual(config.newLinkFormat, 'shortest');
  assert.strictEqual(config.attachmentFolderPath, 'posts/assets');
  assert.ok(files.has('posts/series/s.md'), '整理不动自建文件夹');

  // 新建文章：建在 drafts，写入分类和标签；分类候选来自已有文章
  add('posts/2024/cat.md', { title: 'c', slug: 'cat-1', category: '编程' }, '');
  assert.ok(plugin.collectCategories().includes('编程'));
  await plugin.newPost();
  await fake.lastModal.onSubmit('新文章', 'new-1', '编程', ['Caddy', '内网']);
  const created = files.get('posts/drafts/新文章.md');
  assert.ok(created, '新建在 drafts');
  assert.strictEqual(created.fm.category, '编程');
  assert.deepStrictEqual(created.fm.tags, ['Caddy', '内网']);
  assert.ok(created.fm.created);

  // ── 1.4.0：Git 冲突标记、提交者身份 ──
  // 正文里的冲突：报错，状态栏提示，发布 / 转为草稿 / 改 slug 都不改文件
  const conflictBody = '---\ntitle: c\n---\n前\n<<<<<<< HEAD\n我的\n=======\n他的\n>>>>>>> 1a2b3c4\n';
  add('posts/2026/cf.md', { title: 'c', slug: 'cf-1', draft: false }, conflictBody);
  let cf = await plugin.validate(new TFile('posts/2026/cf.md'));
  assert.ok(cf.conflict && cf.errors.length === 1 && cf.errors[0].startsWith('第 5 行起有未解决的 Git 冲突'), JSON.stringify(cf.errors));
  app.workspace.getActiveFile = () => new TFile('posts/2026/cf.md');
  let statusText = '';
  plugin.statusBar = { setText(t) { statusText = t; } };
  await plugin.updateStatus();
  assert.strictEqual(statusText, '⚠ 有未解决的 Git 冲突');
  await new Promise((r) => setTimeout(r, 900));
  executed.length = 0;
  await plugin.setDraft(new TFile('posts/2026/cf.md'), true);
  await plugin.updatePost(new TFile('posts/2026/cf.md'));
  await plugin.changeSlug(new TFile('posts/2026/cf.md'));
  const cfEntry = files.get('posts/2026/cf.md');
  assert.ok(cfEntry && cfEntry.fm.draft === false && cfEntry.fm.lastmod === undefined, '有冲突时不改文件、不移动');
  await new Promise((r) => setTimeout(r, 900));
  assert.deepStrictEqual(executed, [], '有冲突时不推送');

  // 冲突在属性里：Obsidian 解析不出 front matter，也要报冲突而不是「缺少 front matter」
  add('posts/2026/cf2.md', null, '---\ntitle: c\n<<<<<<< HEAD\nslug: a\n=======\nslug: b\n>>>>>>> origin/main\n---\n');
  cf = await plugin.validate(new TFile('posts/2026/cf2.md'));
  assert.ok(cf.errors[0].startsWith('第 3 行起'), JSON.stringify(cf.errors));

  // 代码块里的标记、Markdown 标题下划线、8 个字符的行都不算冲突
  add('posts/2026/cf3.md', { title: 'c', slug: 'cf-3' }, '```diff\n<<<<<<< HEAD\na\n=======\nb\n>>>>>>> main\n```\n\n标题\n=======\n\n<<<<<<<< 八个\n>>>>>>>> 八个\n');
  cf = await plugin.validate(new TFile('posts/2026/cf3.md'));
  assert.deepStrictEqual([cf.errors, !!cf.conflict], [[], false]);

  // 没有提交者身份 / 没装 git：不推送，提示设置方法；身份正常时照常推送
  add('posts/2026/gi.md', { title: 'g', slug: 'gi-1', draft: false, date: '2026-01-01 08:00' }, '');
  for (const [code, expectText, pushed] of [[128, 'git config --global user.email', false], ['ENOENT', '没有找到 git 命令', false], [0, null, true]]) {
    plugin.execGit = async () => code;
    notices.length = 0;
    executed.length = 0;
    await plugin.updatePost(new TFile('posts/2026/gi.md'));
    await new Promise((r) => setTimeout(r, 900));
    assert.strictEqual(executed.length > 0, pushed, `git 退出码 ${code}`);
    if (expectText) assert.ok(notices.some((n) => n.includes('没有推送') && n.includes(expectText)), notices.join('\n'));
  }
  // 启动检查：有 Git 插件且身份缺失时提示一次
  plugin.execGit = async () => 128;
  notices.length = 0;
  await plugin.warnGitProblem();
  assert.ok(notices.some((n) => n.startsWith('Blog：Git 还没有设置提交者身份')));
  // 拿不到仓库路径（移动端）时不检查
  delete plugin.execGit;
  assert.strictEqual(await plugin.gitProblem(), null);

  console.log(process.exitCode ? '\n有失败' : '\n全部通过');
})().catch((e) => {
  console.error(e);
  process.exitCode = 1;
});
