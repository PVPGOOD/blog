-- ever_public：文章是否曾经公开过。删除后只有公开过的文章返回 410 Gone，从未公开的草稿返回 404，不暴露其存在。
ALTER TABLE content.posts ADD COLUMN ever_public boolean NOT NULL DEFAULT false;

UPDATE content.posts SET ever_public = true
WHERE (status = 'Published' AND locked_at IS NULL)
   OR (status IN ('Removed', 'Draft') AND published_at IS NOT NULL AND published_at <= coalesce(removed_at, synced_at));
