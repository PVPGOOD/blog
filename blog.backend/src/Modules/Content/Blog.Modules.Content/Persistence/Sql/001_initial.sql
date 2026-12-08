-- Content 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS content;

CREATE TABLE content.pages (
    key character varying(60) NOT NULL,
    title character varying(200) NOT NULL,
    content_md text NOT NULL,
    content_html text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    version bigint NOT NULL,
    CONSTRAINT pk_pages PRIMARY KEY (key)
);

CREATE TABLE content.posts (
    id uuid NOT NULL,
    slug character varying(120) NOT NULL,
    status character varying(16) NOT NULL,
    category character varying(60),
    tags text[] NOT NULL,
    featured boolean NOT NULL,
    author_id uuid NOT NULL,
    draft_revision_id uuid,
    published_revision_id uuid,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    publish_at timestamp with time zone,
    published_at timestamp with time zone,
    last_published_at timestamp with time zone,
    trashed_at timestamp with time zone,
    version bigint NOT NULL,
    CONSTRAINT pk_posts PRIMARY KEY (id)
);

CREATE TABLE content.revisions (
    id uuid NOT NULL,
    post_id uuid NOT NULL,
    title character varying(200) NOT NULL,
    subtitle character varying(200),
    summary character varying(501) NOT NULL,
    content_md text NOT NULL,
    content_html text NOT NULL,
    cover_image_url character varying(512),
    seo_title character varying(200),
    seo_description character varying(500),
    og_image character varying(512),
    canonical_override character varying(512),
    no_index boolean NOT NULL,
    reading_minutes integer NOT NULL,
    author_id uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_revisions PRIMARY KEY (id),
    CONSTRAINT fk_revisions_posts_post_id FOREIGN KEY (post_id) REFERENCES content.posts (id) ON DELETE CASCADE
);

CREATE TABLE content.slug_history (
    old_slug character varying(120) NOT NULL,
    post_id uuid NOT NULL,
    changed_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_slug_history PRIMARY KEY (old_slug),
    CONSTRAINT fk_slug_history_posts_post_id FOREIGN KEY (post_id) REFERENCES content.posts (id) ON DELETE CASCADE
);

CREATE INDEX ix_posts_category ON content.posts (category);

CREATE INDEX ix_posts_publish_at ON content.posts (publish_at);

CREATE INDEX ix_posts_published_at ON content.posts (published_at);

CREATE UNIQUE INDEX ix_posts_slug ON content.posts (slug);

CREATE INDEX ix_posts_status ON content.posts (status);

CREATE INDEX ix_revisions_post_id ON content.revisions (post_id);

CREATE INDEX ix_slug_history_post_id ON content.slug_history (post_id);
