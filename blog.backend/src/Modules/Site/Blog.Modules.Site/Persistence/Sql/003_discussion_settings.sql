ALTER TABLE site.site_profiles
    ADD COLUMN comments_enabled boolean NOT NULL DEFAULT true,
    ADD COLUMN guestbook_enabled boolean NOT NULL DEFAULT true;
