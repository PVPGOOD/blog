-- 友链设置归 Links 模块所有（此前是站点设置 site.settings.link_apply_enabled）：
--   apply_enabled  是否接受友链申请；关闭时申请接口拒绝，公开目录返回 applyEnabled = false，前台不展示申请入口
-- 只有一行（id = 1）。
CREATE TABLE links.settings (
    id            smallint                 NOT NULL DEFAULT 1 PRIMARY KEY CHECK (id = 1),
    apply_enabled boolean                  NOT NULL DEFAULT true,
    updated_at    timestamp with time zone NOT NULL DEFAULT now()
);
INSERT INTO links.settings (id) VALUES (1);

-- 带上原来站点设置里的值。Links 模块的迁移先于 Site 模块执行（Platform.cs 的注册顺序），
-- Site 的 002 迁移随后才删除旧列；新数据库里 site.settings 此时还不存在，保持默认值。
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'site' AND table_name = 'settings' AND column_name = 'link_apply_enabled') THEN
        EXECUTE 'UPDATE links.settings SET apply_enabled = COALESCE((SELECT link_apply_enabled FROM site.settings LIMIT 1), true) WHERE id = 1';
    END IF;
END $$;
