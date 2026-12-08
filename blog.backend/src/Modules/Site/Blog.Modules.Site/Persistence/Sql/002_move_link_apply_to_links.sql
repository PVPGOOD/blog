-- 友链申请开关移到 Links 模块（links.settings.apply_enabled）。
-- Links 的 005 迁移在本迁移之前执行，已经把原值复制过去（Platform.cs 里 LinksModule 注册在 SiteModule 之前）。
ALTER TABLE site.settings DROP COLUMN link_apply_enabled;
