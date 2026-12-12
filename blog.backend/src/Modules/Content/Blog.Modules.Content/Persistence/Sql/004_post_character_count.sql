-- 统计渲染后正文中的可见字符（含标点）；空白、HTML 标签和独立代码块不计。
ALTER TABLE content.posts ADD COLUMN character_count integer GENERATED ALWAYS AS (
    char_length(regexp_replace(
        regexp_replace(
            regexp_replace(content_html, '<pre(?:[[:space:]][^>]*)?>[^<]*(?:<(?!/pre>)[^<]*)*</pre>|<[^>]+>|&(?:nbsp|#160|#xa0);', '', 'gi'),
            '&(?:#[0-9]+|#x[0-9a-f]+|[a-z][a-z0-9]+);', '·', 'gi'
        ),
        '[[:space:]]', '', 'g'
    ))
) STORED;
