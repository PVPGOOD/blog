-- Site 模块初始结构（由 EF Core 迁移生成的最终状态，去除了 EF 迁移历史）。
-- 已由 EF 迁移过的数据库会被识别为基线，不会重复执行。

CREATE SCHEMA IF NOT EXISTS site;

CREATE TABLE site.settings (
    id uuid NOT NULL,
    site_url character varying(255) NOT NULL,
    site_title character varying(120) NOT NULL,
    site_description character varying(500) NOT NULL,
    title_template character varying(120) NOT NULL,
    default_og_image character varying(512),
    author_name character varying(80) NOT NULL,
    author_url character varying(512),
    locale character varying(16) NOT NULL,
    twitter_handle character varying(40),
    seo_enabled boolean NOT NULL,
    sitemap_enabled boolean NOT NULL,
    rss_enabled boolean NOT NULL,
    rss_full_content boolean NOT NULL,
    link_apply_enabled boolean NOT NULL,
    google_site_verification character varying(255),
    bing_site_verification character varying(255),
    index_now_key character varying(128),
    updated_at timestamp with time zone NOT NULL,
    version bigint NOT NULL,
    CONSTRAINT pk_settings PRIMARY KEY (id)
);

CREATE TABLE site.site_profiles (
    id uuid NOT NULL,
    avatar_url character varying(512),
    hero_title character varying(120) NOT NULL,
    hero_subtitle character varying(300) NOT NULL,
    social_links jsonb NOT NULL,
    series_title character varying(60) NOT NULL,
    series_subtitle character varying(200) NOT NULL,
    series jsonb NOT NULL,
    about_subtitle character varying(200) NOT NULL,
    footer_note character varying(200),
    updated_at timestamp with time zone NOT NULL,
    version bigint NOT NULL,
    CONSTRAINT pk_site_profiles PRIMARY KEY (id)
);

ALTER TABLE site.site_profiles ADD blocks jsonb NOT NULL DEFAULT '[]';

ALTER TABLE site.site_profiles ADD pages jsonb NOT NULL DEFAULT '[]';

ALTER TABLE site.site_profiles ADD posts_per_page integer NOT NULL DEFAULT 6;
