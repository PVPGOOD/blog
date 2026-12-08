-- 友链自动隐藏与头像缓存：
--   check_final_url       跟随重定向后实际到达的地址
--   check_failures        连续无法访问的次数（可访问时归零）
--   suspended_at / _reason  自动隐藏：跳转到其他网站或连续多次无法访问时前台不展示，恢复正常后自动清除
--   avatar_cached_url     缓存到本站图片库的头像（/media/{sha256}.{ext}），前台只展示它，不再热链外站图片
--   avatar_cached_source  缓存来源（手动填写的头像或识别到的站点图标），来源变化时重新缓存
ALTER TABLE links.links ADD COLUMN check_final_url character varying(512);
ALTER TABLE links.links ADD COLUMN check_failures integer NOT NULL DEFAULT 0;
ALTER TABLE links.links ADD COLUMN suspended_at timestamp with time zone;
ALTER TABLE links.links ADD COLUMN suspended_reason character varying(200);
ALTER TABLE links.links ADD COLUMN avatar_cached_url character varying(120);
ALTER TABLE links.links ADD COLUMN avatar_cached_source character varying(512);

-- 让定时任务启动后立即重新检查全部友链，尽快把现有头像缓存到本站
UPDATE links.links SET checked_at = NULL WHERE deleted_at IS NULL;
