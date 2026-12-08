// 首屏脚本（外链而非内联，便于 CSP 只允许 script-src 'self'）：
//   1. 防闪烁：在 Vue 加载前应用主题 / 字体的 dataset 标记
//   2. 异步加载 Google Fonts CSS：由脚本插入的样式表不阻塞渲染，替代原来的 onload 内联事件
(function () {
  try {
    var theme =
      localStorage.getItem('theme-v2') ||
      (window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
    document.documentElement.dataset.theme = theme;

    var fontRaw = localStorage.getItem('font-state-v3');
    if (fontRaw) {
      var fs = JSON.parse(fontRaw);
      if (fs.site && fs.site.family) document.documentElement.dataset.siteFont = fs.site.family;
      if (fs.reader && fs.reader.family) document.documentElement.dataset.readerFont = fs.reader.family;
    }
  } catch (e) {}

  var preload = document.querySelector('link[data-async-css]');
  if (preload) {
    var sheet = document.createElement('link');
    sheet.rel = 'stylesheet';
    sheet.href = preload.href;
    document.head.appendChild(sheet);
  }
})();
