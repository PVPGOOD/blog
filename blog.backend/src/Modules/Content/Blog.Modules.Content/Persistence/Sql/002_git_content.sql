-- 文章改由 Git 内容仓库管理（D35，见 docs/content-lifecycle.md）：
--   数据库里的文章是内容仓库某个提交的只读投影，不再有修订表、草稿 / 线上两份内容。
--
-- 旧的文章、修订、slug 历史整体移到 content_legacy schema 保留（索引与约束随表一起移动，不会与新表重名），
-- 需要时可以导出成 Markdown 放进内容仓库；确认不需要后可直接 DROP SCHEMA content_legacy CASCADE。

CREATE SCHEMA IF NOT EXISTS content_legacy;
ALTER TABLE content.slug_history SET SCHEMA content_legacy;
ALTER TABLE content.revisions SET SCHEMA content_legacy;
ALTER TABLE content.posts SET SCHEMA content_legacy;

CREATE TABLE content.posts (
    id uuid NOT NULL,
    slug character varying(120) NOT NULL,
    status character varying(16) NOT NULL,
    title character varying(200) NOT NULL,
    subtitle character varying(200),
    summary character varying(501) NOT NULL,
    content_md text NOT NULL,
    content_html text NOT NULL,
    cover_image_url character varying(512),
    category character varying(60),
    tags text[] NOT NULL,
    featured boolean NOT NULL,
    seo_title character varying(200),
    seo_description character varying(500),
    og_image character varying(512),
    canonical_override character varying(512),
    no_index boolean NOT NULL,
    reading_minutes integer NOT NULL,
    redirect_from text[] NOT NULL,
    -- 定时发布时间（status = Scheduled 时有值）
    publish_at timestamp with time zone,
    -- 首次发布时间（front matter 的 date，或首次同步为已发布的时间）
    published_at timestamp with time zone,
    -- 公开内容最后更新时间（front matter 的 lastmod，或内容哈希变化的同步时间）
    updated_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL,
    -- 来源：仓库内路径、最后同步的提交、源文件与改写后内容的哈希（没变化就跳过）
    source_path character varying(512) NOT NULL,
    source_commit character varying(64) NOT NULL,
    source_hash character(64) NOT NULL,
    synced_at timestamp with time zone NOT NULL,
    removed_at timestamp with time zone,
    -- 紧急下线
    locked_at timestamp with time zone,
    lock_reason character varying(200),
    CONSTRAINT pk_posts PRIMARY KEY (id)
);

CREATE UNIQUE INDEX ix_posts_slug ON content.posts (slug);
CREATE INDEX ix_posts_status ON content.posts (status);
CREATE INDEX ix_posts_published_at ON content.posts (published_at);
CREATE INDEX ix_posts_publish_at ON content.posts (publish_at);
CREATE INDEX ix_posts_category ON content.posts (category);
CREATE INDEX ix_posts_source_path ON content.posts (source_path);

-- 旧地址：front matter 的 redirect_from，以及同步时检测到的 slug 变更（origin = auto）
CREATE TABLE content.slug_history (
    old_slug character varying(120) NOT NULL,
    post_id uuid NOT NULL,
    origin character varying(16) NOT NULL,
    changed_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_slug_history PRIMARY KEY (old_slug),
    CONSTRAINT fk_slug_history_posts_post_id FOREIGN KEY (post_id) REFERENCES content.posts (id) ON DELETE CASCADE
);

CREATE INDEX ix_slug_history_post_id ON content.slug_history (post_id);

-- 仓库里的图片，按 SHA-256 寻址；last_seen_at 超过保留期且不再被引用的由定时任务清理
CREATE TABLE content.assets (
    hash character(64) NOT NULL,
    content_type character varying(100) NOT NULL,
    size integer NOT NULL,
    data bytea NOT NULL,
    created_at timestamp with time zone NOT NULL,
    last_seen_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_assets PRIMARY KEY (hash)
);

CREATE TABLE content.sync_runs (
    id uuid NOT NULL,
    trigger character varying(16) NOT NULL,
    outcome character varying(16) NOT NULL,
    commit character varying(64),
    started_at timestamp with time zone NOT NULL,
    finished_at timestamp with time zone NOT NULL,
    added integer NOT NULL,
    updated integer NOT NULL,
    removed integer NOT NULL,
    unchanged integer NOT NULL,
    errors jsonb NOT NULL,
    warnings jsonb NOT NULL,
    CONSTRAINT pk_sync_runs PRIMARY KEY (id)
);

CREATE INDEX ix_sync_runs_started_at ON content.sync_runs (started_at DESC);

-- 内容仓库连接（单行）。令牌与 Webhook 密钥用 DataProtection 加密后保存
CREATE TABLE content.repository (
    id smallint NOT NULL DEFAULT 1,
    gitea_url character varying(512) NOT NULL,
    owner character varying(100) NOT NULL,
    name character varying(100) NOT NULL,
    branch character varying(100) NOT NULL,
    web_url character varying(512) NOT NULL,
    clone_url character varying(512) NOT NULL,
    token_user character varying(100) NOT NULL,
    token_protected text NOT NULL,
    webhook_id bigint,
    webhook_url character varying(512),
    webhook_secret_protected text,
    connected_at timestamp with time zone NOT NULL,
    last_webhook_at timestamp with time zone,
    CONSTRAINT pk_repository PRIMARY KEY (id),
    CONSTRAINT ck_repository_single_row CHECK (id = 1)
);
