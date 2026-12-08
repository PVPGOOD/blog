<script setup lang="ts">
import { Icon } from '@blog/common/components'
import { useSiteSettings } from './SiteSettings'

const {
  open, show, hide,
  fonts, settings, options,
  inReader,
  siteSizePx, siteWeight, articleSizePx, articleWeight, readerWidthPx, rangeStyle,
  theme, toggleTheme,
  setSiteFamily, setReaderFamily,
  resetAll,
} = useSiteSettings()
</script>

<template>
  <button
    class="settings-trigger btn-icon"
    aria-label="站内设置"
    title="站内设置"
    @click="show"
  >
    <Icon name="sliders" :size="16" />
  </button>

  <Teleport to="body">
    <Transition name="fade">
      <div v-if="open" class="settings-mask" @click.self="hide">
        <Transition name="slide" appear>
          <section v-if="open" class="settings-panel" role="dialog" aria-label="站内设置">
            <header class="ss-head">
              <div>
                <h2 class="ss-title">站内设置</h2>
                <p class="ss-sub">字体 · 字号 · 阅读 · 主题</p>
              </div>
              <button class="ss-close btn-icon" aria-label="关闭" @click="hide">
                <Icon name="close" :size="16" />
              </button>
            </header>

            <div class="ss-body">
              <!-- 主题 -->
              <section class="grp">
                <header class="grp-head">
                  <span class="grp-name">外观</span>
                  <span class="grp-desc">主题模式</span>
                </header>
                <div class="seg font-seg">
                  <button
                    :class="['seg-btn', { active: theme === 'light' }]"
                    @click="theme === 'dark' && toggleTheme()"
                  >
                    <Icon name="sun" :size="13" />
                    <span>浅色</span>
                  </button>
                  <button
                    :class="['seg-btn', { active: theme === 'dark' }]"
                    @click="theme === 'light' && toggleTheme()"
                  >
                    <Icon name="moon" :size="13" />
                    <span>深色</span>
                  </button>
                </div>
              </section>

              <!-- 站点字体 -->
              <section class="grp">
                <header class="grp-head">
                  <span class="grp-name">站点字体</span>
                  <span class="grp-desc">导航 · 列表 · 卡片</span>
                </header>
                <div class="seg font-seg">
                  <button
                    v-for="f in fonts.options.siteFamilies"
                    :key="f.key"
                    :class="['seg-btn', { active: fonts.state.site.family === f.key }]"
                    :data-font="f.key"
                    @click="setSiteFamily(f.key)"
                  >
                    <span class="seg-sample">{{ f.sample }}</span>
                    <span class="seg-name">{{ f.label }}</span>
                  </button>
                </div>
              </section>

              <!-- 站点字号 -->
              <section class="grp">
                <header class="grp-head">
                  <span class="grp-name">站点字号</span>
                  <span class="range-value">{{ siteSizePx }}<small>px</small></span>
                </header>
                <div class="range-control">
                  <input
                    v-model.number="siteSizePx"
                    class="range-input"
                    type="range"
                    min="14"
                    max="20"
                    step="1"
                    aria-label="站点字号"
                    :style="rangeStyle(siteSizePx, 14, 20)"
                  />
                </div>
              </section>

              <section class="grp">
                <header class="grp-head">
                  <span class="grp-name">站点字重</span>
                  <span class="range-value">{{ siteWeight }}</span>
                </header>
                <div class="range-control">
                  <input
                    v-model.number="siteWeight"
                    class="range-input"
                    type="range"
                    min="400"
                    max="700"
                    step="100"
                    aria-label="站点字重"
                    :style="rangeStyle(siteWeight, 400, 700)"
                  />
                </div>
              </section>

              <hr class="grp-sep" />

              <!-- 阅读字体 -->
              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">阅读字体</span>
                  <span class="grp-desc">仅文章页生效</span>
                </header>
                <div class="seg font-seg">
                  <button
                    v-for="f in fonts.options.readerFamilies"
                    :key="f.key"
                    :class="['seg-btn', { active: fonts.state.reader.family === f.key }]"
                    :data-font="f.key"
                    @click="setReaderFamily(f.key)"
                  >
                    <span class="seg-sample">{{ f.sample }}</span>
                    <span class="seg-name">{{ f.label }}</span>
                  </button>
                </div>
              </section>

              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">文章字重</span>
                  <span class="range-value">{{ articleWeight }}</span>
                </header>
                <div class="range-control">
                  <input
                    v-model.number="articleWeight"
                    class="range-input"
                    type="range"
                    min="400"
                    max="700"
                    step="100"
                    aria-label="文章字重"
                    :style="rangeStyle(articleWeight, 400, 700)"
                  />
                </div>
              </section>

              <!-- 文章字号 -->
              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">文章字号</span>
                  <span class="range-value">{{ articleSizePx }}<small>px</small></span>
                </header>
                <div class="range-control">
                  <input
                    v-model.number="articleSizePx"
                    class="range-input"
                    type="range"
                    min="15"
                    max="24"
                    step="1"
                    aria-label="文章字号"
                    :style="rangeStyle(articleSizePx, 15, 24)"
                  />
                </div>
              </section>

              <!-- 阅读宽度 -->
              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">阅读宽度</span>
                  <span class="range-value">{{ readerWidthPx }}<small>px</small></span>
                </header>
                <div class="range-control">
                  <input
                    v-model.number="readerWidthPx"
                    class="range-input"
                    type="range"
                    min="620"
                    max="1000"
                    step="10"
                    aria-label="阅读宽度"
                    :style="rangeStyle(readerWidthPx, 620, 1000)"
                  />
                </div>
              </section>

              <!-- 阅读样式 -->
              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">阅读样式</span>
                  <span class="grp-desc">仅文章页生效</span>
                </header>
                <div class="style-pick">
                  <button
                    v-for="r in options.readingStyles"
                    :key="r.key"
                    :class="['style-card', { active: settings.readingStyle === r.key }]"
                    :title="r.desc"
                    @click="settings.readingStyle = r.key"
                  >
                    <span class="style-preview" :data-style="r.key" aria-hidden="true">
                      <span class="ln title" />
                      <span class="ln" />
                      <span class="ln short" />
                      <span class="ln" />
                    </span>
                    <span class="style-meta">
                      <span class="style-label">{{ r.label }}</span>
                      <span class="style-desc">{{ r.desc }}</span>
                    </span>
                  </button>
                </div>
              </section>

              <!-- 目录模式 -->
              <section class="grp" :class="{ highlight: inReader }">
                <header class="grp-head">
                  <span class="grp-name">文章目录</span>
                  <span class="grp-desc">侧栏 ToC 显示</span>
                </header>
                <div class="seg">
                  <button
                    v-for="m in options.tocModes"
                    :key="m.key"
                    :class="['seg-btn', { active: settings.tocMode === m.key }]"
                    :title="m.desc"
                    @click="settings.tocMode = m.key"
                  >
                    {{ m.label }}
                  </button>
                </div>
              </section>
            </div>

            <footer class="ss-foot">
              <button class="ss-foot-btn" @click="resetAll">
                <Icon name="reset" :size="12" />
                <span>重置全部</span>
              </button>
              <button class="ss-foot-btn primary" @click="hide">完成</button>
            </footer>
          </section>
        </Transition>
      </div>
    </Transition>
  </Teleport>
</template>

<style scoped src="./SiteSettings.css"></style>
