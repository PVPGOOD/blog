-- Comments 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS comments;

CREATE TABLE comments.comments (
    id uuid NOT NULL,
    scope character varying(140) NOT NULL,
    post_id uuid,
    parent_id uuid,
    thread_root_id uuid NOT NULL,
    user_id uuid,
    guest_name character varying(40),
    guest_email character varying(254),
    guest_website character varying(512),
    content_md text NOT NULL,
    content_html text NOT NULL,
    status character varying(16) NOT NULL,
    ip_hash character varying(64),
    anon_token character varying(64),
    user_agent character varying(256),
    like_count integer NOT NULL,
    dislike_count integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    deleted_at timestamp with time zone,
    CONSTRAINT pk_comments PRIMARY KEY (id),
    CONSTRAINT fk_comments_comments_parent_id FOREIGN KEY (parent_id) REFERENCES comments.comments (id) ON DELETE RESTRICT
);

CREATE TABLE comments.votes (
    id uuid NOT NULL,
    comment_id uuid NOT NULL,
    user_id uuid,
    anon_token character varying(64),
    vote character varying(16) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_votes PRIMARY KEY (id),
    CONSTRAINT fk_votes_comments_comment_id FOREIGN KEY (comment_id) REFERENCES comments.comments (id) ON DELETE CASCADE
);

CREATE INDEX ix_comments_parent_id ON comments.comments (parent_id);

CREATE INDEX ix_comments_post_id ON comments.comments (post_id);

CREATE INDEX ix_comments_scope_created_at ON comments.comments (scope, created_at);

CREATE INDEX ix_comments_status ON comments.comments (status);

CREATE INDEX ix_comments_thread_root_id ON comments.comments (thread_root_id);

CREATE UNIQUE INDEX ix_votes_comment_id_anon_token ON comments.votes (comment_id, anon_token) WHERE anon_token IS NOT NULL;

CREATE UNIQUE INDEX ix_votes_comment_id_user_id ON comments.votes (comment_id, user_id) WHERE user_id IS NOT NULL;
