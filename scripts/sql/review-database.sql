-- Read-only checks; no application records or credentials are returned.
BEGIN READ ONLY;

SELECT table_name, column_name, data_type
FROM information_schema.columns
WHERE table_schema = 'public' AND data_type IN ('json', 'jsonb')
ORDER BY table_name, column_name;

-- Equality checks on referencing columns need an unfiltered index prefix.
SELECT c.conrelid::regclass AS table_name, c.conname AS foreign_key_without_index_prefix
FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace
WHERE n.nspname = 'public' AND c.contype = 'f' AND NOT EXISTS (
    SELECT 1 FROM pg_index i JOIN pg_class x ON x.oid = i.indexrelid JOIN pg_am a ON a.oid = x.relam
    WHERE i.indrelid = c.conrelid AND i.indisvalid AND i.indisready AND i.indpred IS NULL
        AND a.amname = 'btree' AND (i.indkey::smallint[])[0:cardinality(c.conkey)-1] @> c.conkey
);

SELECT c.relname AS tenant_table, c.relrowsecurity AS rls_enabled, c.relforcerowsecurity AS rls_forced,
    EXISTS (
        SELECT 1 FROM pg_index i JOIN pg_class x ON x.oid = i.indexrelid JOIN pg_am am ON am.oid = x.relam
        WHERE i.indrelid = c.oid AND i.indisvalid AND i.indisready AND i.indpred IS NULL
            AND am.amname = 'btree' AND i.indkey[0] = a.attnum
    ) AS tenant_index_prefix
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
JOIN pg_attribute a ON a.attrelid = c.oid
    AND a.attname = CASE WHEN c.relname = 'tenants' THEN 'id' ELSE 'tenant_id' END AND NOT a.attisdropped
WHERE n.nspname = 'public' AND c.relkind = 'r'
ORDER BY c.relname;

SELECT i.indexrelid::regclass AS invalid_index
FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace
WHERE n.nspname = 'public' AND (NOT i.indisvalid OR NOT i.indisready);

SELECT c.conrelid::regclass AS table_name, c.conname AS unvalidated_constraint
FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace
WHERE n.nspname = 'public' AND NOT c.convalidated;

SELECT stxname, stxkeys, stxkind FROM pg_statistic_ext WHERE stxnamespace = 'public'::regnamespace;

SELECT relname, n_live_tup, n_dead_tup, last_autovacuum, last_autoanalyze
FROM pg_stat_user_tables WHERE schemaname = 'public' ORDER BY relname;

COMMIT;
