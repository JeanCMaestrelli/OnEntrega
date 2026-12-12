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

SELECT c.conrelid::regclass AS table_name, c.conname AS invalid_or_unenforced_constraint
FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace
WHERE n.nspname = 'public' AND (NOT c.convalidated OR NOT c.conenforced);

-- Compare complete definitions; an unused index on a small database is not proof of redundancy.
SELECT a.indexrelid::regclass AS first_index, b.indexrelid::regclass AS identical_index
FROM pg_index a JOIN pg_index b ON a.indrelid = b.indrelid AND a.indexrelid < b.indexrelid
JOIN pg_class t ON t.oid = a.indrelid
WHERE t.relnamespace = 'public'::regnamespace
    AND a.indkey = b.indkey AND a.indclass = b.indclass AND a.indcollation = b.indcollation
    AND a.indoption = b.indoption AND a.indisunique = b.indisunique
    AND a.indnullsnotdistinct = b.indnullsnotdistinct
    AND pg_get_expr(a.indpred,a.indrelid) IS NOT DISTINCT FROM pg_get_expr(b.indpred,b.indrelid)
    AND pg_get_expr(a.indexprs,a.indrelid) IS NOT DISTINCT FROM pg_get_expr(b.indexprs,b.indrelid);

-- PostgreSQL numeric NaN compares greater than zero; API decimal validation alone is not a database constraint.
SELECT 'catalog_products' AS table_name, count(*) AS nonfinite_rows FROM catalog_products
WHERE exchange_price = 'NaN'::numeric OR full_container_price = 'NaN'::numeric OR empty_container_price = 'NaN'::numeric OR unit_price = 'NaN'::numeric
UNION ALL SELECT 'orders',count(*) FROM orders WHERE total = 'NaN'::numeric
UNION ALL SELECT 'order_items',count(*) FROM order_items WHERE unit_price = 'NaN'::numeric OR line_total = 'NaN'::numeric
UNION ALL SELECT 'order_dispatches',count(*) FROM order_dispatches WHERE delivered_amount = 'NaN'::numeric OR paid_amount = 'NaN'::numeric
UNION ALL SELECT 'order_dispatch_items',count(*) FROM order_dispatch_items WHERE unit_price = 'NaN'::numeric
UNION ALL SELECT 'order_payments',count(*) FROM order_payments WHERE amount = 'NaN'::numeric;

SELECT relname,n_tup_upd,n_tup_hot_upd FROM pg_stat_user_tables WHERE relname = 'operational_shifts';

SELECT stxname, stxkeys, stxkind FROM pg_statistic_ext WHERE stxnamespace = 'public'::regnamespace;

SELECT relname, n_live_tup, n_dead_tup, last_autovacuum, last_autoanalyze
FROM pg_stat_user_tables WHERE schemaname = 'public' ORDER BY relname;

COMMIT;
