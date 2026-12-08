-- Identity 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS identity;

CREATE TABLE identity.roles (
    name character varying(40) NOT NULL,
    description character varying(200) NOT NULL,
    CONSTRAINT pk_roles PRIMARY KEY (name)
);

CREATE TABLE identity.users (
    id uuid NOT NULL,
    email character varying(254) NOT NULL,
    username character varying(40) NOT NULL,
    avatar_url character varying(512),
    website character varying(512),
    created_at timestamp with time zone NOT NULL,
    last_login_at timestamp with time zone,
    CONSTRAINT pk_users PRIMARY KEY (id)
);

CREATE TABLE identity.role_permissions (
    role_name character varying(40) NOT NULL,
    permission character varying(80) NOT NULL,
    CONSTRAINT pk_role_permissions PRIMARY KEY (role_name, permission),
    CONSTRAINT fk_role_permissions_roles_role_name FOREIGN KEY (role_name) REFERENCES identity.roles (name) ON DELETE CASCADE
);

CREATE TABLE identity.api_tokens (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    name character varying(80) NOT NULL,
    prefix character varying(16) NOT NULL,
    token_hash character varying(64) NOT NULL,
    scopes text[] NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone,
    last_used_at timestamp with time zone,
    revoked_at timestamp with time zone,
    CONSTRAINT pk_api_tokens PRIMARY KEY (id),
    CONSTRAINT fk_api_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES identity.users (id) ON DELETE CASCADE
);

CREATE TABLE identity.external_logins (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    provider character varying(40) NOT NULL,
    subject character varying(256) NOT NULL,
    email character varying(254),
    created_at timestamp with time zone NOT NULL,
    last_used_at timestamp with time zone,
    CONSTRAINT pk_external_logins PRIMARY KEY (id),
    CONSTRAINT fk_external_logins_users_user_id FOREIGN KEY (user_id) REFERENCES identity.users (id) ON DELETE CASCADE
);

CREATE TABLE identity.password_credentials (
    user_id uuid NOT NULL,
    hash character varying(256) NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_password_credentials PRIMARY KEY (user_id),
    CONSTRAINT fk_password_credentials_users_user_id FOREIGN KEY (user_id) REFERENCES identity.users (id) ON DELETE CASCADE
);

CREATE TABLE identity.sessions (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    token_hash character varying(64) NOT NULL,
    auth_method character varying(40) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    last_seen_at timestamp with time zone NOT NULL,
    ip_hash character varying(64),
    user_agent character varying(256),
    CONSTRAINT pk_sessions PRIMARY KEY (id),
    CONSTRAINT fk_sessions_users_user_id FOREIGN KEY (user_id) REFERENCES identity.users (id) ON DELETE CASCADE
);

CREATE TABLE identity.user_roles (
    user_id uuid NOT NULL,
    role_name character varying(40) NOT NULL,
    CONSTRAINT pk_user_roles PRIMARY KEY (user_id, role_name),
    CONSTRAINT fk_user_roles_roles_role_name FOREIGN KEY (role_name) REFERENCES identity.roles (name) ON DELETE CASCADE,
    CONSTRAINT fk_user_roles_users_user_id FOREIGN KEY (user_id) REFERENCES identity.users (id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX ix_api_tokens_token_hash ON identity.api_tokens (token_hash);

CREATE INDEX ix_api_tokens_user_id ON identity.api_tokens (user_id);

CREATE UNIQUE INDEX ix_external_logins_provider_subject ON identity.external_logins (provider, subject);

CREATE INDEX ix_external_logins_user_id ON identity.external_logins (user_id);

CREATE INDEX ix_sessions_expires_at ON identity.sessions (expires_at);

CREATE UNIQUE INDEX ix_sessions_token_hash ON identity.sessions (token_hash);

CREATE INDEX ix_sessions_user_id ON identity.sessions (user_id);

CREATE INDEX ix_user_roles_role_name ON identity.user_roles (role_name);

CREATE UNIQUE INDEX ix_users_email ON identity.users (email);
