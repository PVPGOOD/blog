-- 搜索引擎 / AI / 社交预览等爬虫对站点的抓取记录（服务端识别，不依赖前端上报）。
-- 由前台边缘函数转发访客 UA，SEO 相关接口（resolve、robots、sitemap、RSS）识别后写入。

CREATE TABLE analytics.crawler_hits (
    id bigserial NOT NULL,
    crawler character varying(40) NOT NULL,
    category character varying(16) NOT NULL,
    path character varying(512) NOT NULL,
    status integer NOT NULL,
    user_agent character varying(256),
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_crawler_hits PRIMARY KEY (id)
);

CREATE INDEX ix_crawler_hits_created_at ON analytics.crawler_hits (created_at);

CREATE INDEX ix_crawler_hits_crawler_created_at ON analytics.crawler_hits (crawler, created_at);
