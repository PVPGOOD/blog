-- Links 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS links;

CREATE TABLE links.groups (
    id uuid NOT NULL,
    name character varying(60) NOT NULL,
    description character varying(500),
    cover_image_url character varying(512),
    sort_order integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    version bigint NOT NULL,
    CONSTRAINT pk_groups PRIMARY KEY (id)
);

CREATE TABLE links.links (
    id uuid NOT NULL,
    name character varying(80) NOT NULL,
    url character varying(512) NOT NULL,
    description character varying(500),
    avatar_url character varying(512),
    group_id uuid,
    status character varying(16) NOT NULL,
    contact_email character varying(254),
    apply_message character varying(1000),
    sort_order integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    approved_at timestamp with time zone,
    deleted_at timestamp with time zone,
    version bigint NOT NULL,
    CONSTRAINT pk_links PRIMARY KEY (id),
    CONSTRAINT fk_links_groups_group_id FOREIGN KEY (group_id) REFERENCES links.groups (id) ON DELETE SET NULL
);

CREATE INDEX ix_links_group_id ON links.links (group_id);

CREATE INDEX ix_links_status ON links.links (status);

CREATE UNIQUE INDEX ix_links_url ON links.links (url) WHERE deleted_at IS NULL;
