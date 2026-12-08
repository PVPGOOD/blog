-- 友链 SEO 与健康检查：
--   rel           链接属性：follow（默认，正常关注）/ nofollow / sponsored（赞助、付费）/ ugc（用户提交未审核内容）
--   backlink_url  对方挂本站链接的页面（通常是对方的友链页），为空时检查对方首页
--   check_*       最近一次健康检查：对方网站状态码（0 = 无法访问）、是否检测到回链、检查时间、错误信息

ALTER TABLE links.links ADD COLUMN rel character varying(16) NOT NULL DEFAULT 'follow';
ALTER TABLE links.links ADD COLUMN backlink_url character varying(512);
ALTER TABLE links.links ADD COLUMN check_status integer;
ALTER TABLE links.links ADD COLUMN has_backlink boolean;
ALTER TABLE links.links ADD COLUMN checked_at timestamp with time zone;
ALTER TABLE links.links ADD COLUMN check_error character varying(200);
