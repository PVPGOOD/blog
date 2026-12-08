-- Media 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS media;

CREATE TABLE media.files (
    id uuid NOT NULL,
    object_key character varying(512) NOT NULL,
    public_url character varying(1024) NOT NULL,
    original_name character varying(255),
    content_type character varying(120) NOT NULL,
    size bigint NOT NULL,
    status character varying(16) NOT NULL,
    post_id uuid,
    uploader_id uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    confirmed_at timestamp with time zone,
    CONSTRAINT pk_files PRIMARY KEY (id)
);

CREATE UNIQUE INDEX ix_files_object_key ON media.files (object_key);

CREATE INDEX ix_files_post_id ON media.files (post_id);

CREATE INDEX ix_files_status_created_at ON media.files (status, created_at);
