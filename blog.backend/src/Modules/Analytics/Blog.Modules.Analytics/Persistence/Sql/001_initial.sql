-- Analytics 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS analytics;

CREATE TABLE analytics.page_views (
    id uuid NOT NULL,
    path character varying(512) NOT NULL,
    post_id uuid,
    post_slug character varying(120),
    title character varying(200),
    referrer character varying(1024),
    source_type character varying(20) NOT NULL,
    source_name character varying(80),
    utm_source character varying(80),
    utm_medium character varying(80),
    utm_campaign character varying(80),
    ip_hash character varying(64),
    user_agent character varying(256),
    device_type character varying(16) NOT NULL,
    is_bot boolean NOT NULL,
    session_token character varying(64) NOT NULL,
    is_unique boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_page_views PRIMARY KEY (id)
);

CREATE TABLE analytics.post_view_counters (
    post_id uuid NOT NULL,
    views integer NOT NULL,
    CONSTRAINT pk_post_view_counters PRIMARY KEY (post_id)
);

CREATE INDEX ix_page_views_created_at ON analytics.page_views (created_at);

CREATE INDEX ix_page_views_post_id ON analytics.page_views (post_id);

CREATE INDEX ix_page_views_session_token_path_created_at ON analytics.page_views (session_token, path, created_at);
