-- 友链检查简化：只确认对方网站可访问并识别站点图标，不再检查对方是否挂了本站链接（回链）
--   site_icon_url  自动识别的对方站点图标（从对方首页获取并确认是图片）；未手动填写头像时作为公开头像
ALTER TABLE links.links DROP COLUMN backlink_url;
ALTER TABLE links.links DROP COLUMN has_backlink;
ALTER TABLE links.links ADD COLUMN site_icon_url character varying(512);
