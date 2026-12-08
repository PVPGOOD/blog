-- Audit 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS audit;

CREATE TABLE audit.entries (
    id uuid NOT NULL,
    occurred_at timestamp with time zone NOT NULL,
    source character varying(16) NOT NULL,
    actor_kind character varying(16) NOT NULL,
    actor_id uuid,
    actor_name character varying(80),
    action character varying(80) NOT NULL,
    target_type character varying(40),
    target_id character varying(120),
    summary character varying(300),
    status_code integer,
    method character varying(10),
    path character varying(512),
    ip_hash character varying(64),
    CONSTRAINT pk_entries PRIMARY KEY (id)
);

CREATE INDEX ix_entries_action ON audit.entries (action);

CREATE INDEX ix_entries_occurred_at ON audit.entries (occurred_at);

CREATE INDEX ix_entries_target_type_target_id ON audit.entries (target_type, target_id);
