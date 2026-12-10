ALTER TABLE analytics.page_views ADD COLUMN visit_ip inet;
ALTER TABLE analytics.page_views ALTER COLUMN user_agent TYPE character varying(512);

CREATE INDEX ix_page_views_visit_ip_created_at
    ON analytics.page_views (visit_ip, created_at DESC)
    WHERE visit_ip IS NOT NULL;
