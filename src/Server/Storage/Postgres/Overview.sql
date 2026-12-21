-- One statement gives the entire dashboard a consistent snapshot.
WITH windowed AS NOT MATERIALIZED (
    SELECT installation,day,version,eligible,attempted,succeeded,failed
    FROM gamepilot.snapshots WHERE source=$1 AND day BETWEEN $2 AND $3
), filtered AS MATERIALIZED (
    SELECT * FROM windowed WHERE $4::text IS NULL OR version=$4
), users AS MATERIALIZED (
    SELECT installation, bit_or(eligible) eligible, bit_or(attempted) attempted,
           bit_or(succeeded) succeeded, bit_or(failed) failed,
           count(*) FILTER (WHERE succeeded<>0) active_days
    FROM filtered GROUP BY installation
), totals AS (
    SELECT count(*) FILTER (WHERE succeeded<>0) active,
           count(*) FILTER (WHERE succeeded & 215 <> 0) manual,
           count(*) FILTER (WHERE succeeded & 40 <> 0) automatic,
           count(*) FILTER (WHERE active_days>=2) repeat
    FROM users
), daily AS (
    SELECT day,count(*) active,
           count(*) FILTER (WHERE succeeded & 215 <> 0) manual,
           count(*) FILTER (WHERE succeeded & 40 <> 0) automatic
    FROM filtered WHERE succeeded<>0 GROUP BY day
), features AS (
    SELECT bit, count(*) FILTER (WHERE u.succeeded<>0 AND u.eligible & bit<>0) eligible,
           count(*) FILTER (WHERE u.attempted & bit<>0) attempted,
           count(*) FILTER (WHERE u.succeeded & bit<>0) succeeded,
           count(*) FILTER (WHERE u.failed & bit<>0) failed
    FROM (SELECT 1<<i AS bit FROM generate_series(0,7) i) bits
    LEFT JOIN users u ON true GROUP BY bit
), repeated AS (
    SELECT bit,count(*) repeated FROM (
        SELECT installation,1<<i AS bit FROM filtered CROSS JOIN generate_series(0,7) i
        WHERE succeeded & (1<<i) <> 0 GROUP BY installation,i HAVING count(*)>=2
    ) grouped GROUP BY bit
)
SELECT jsonb_build_object(
    'today',$3::date,'days',$3::date-$2::date+1,'snapshots',(SELECT count(*) FROM filtered),
    'versions',ARRAY(SELECT version FROM (SELECT DISTINCT version FROM windowed) v
                     ORDER BY string_to_array(version,'.')::int[] DESC),
    'totals',(SELECT to_jsonb(t) FROM totals t),
    'trend',(SELECT jsonb_agg(jsonb_build_object('day',$2::date+i,'totals',jsonb_build_object(
        'active',coalesce(active,0),'manual',coalesce(manual,0),'automatic',coalesce(automatic,0),'repeat',0)) ORDER BY i)
        FROM generate_series(0,$3::date-$2::date) i LEFT JOIN daily d ON day=$2::date+i),
    'features',(SELECT jsonb_agg(jsonb_build_object('key',($5::text[])[n+1],
        'eligible',eligible,'attempted',attempted,'succeeded',succeeded,'failed',failed,
        'repeated',coalesce(repeated,0)) ORDER BY n)
        FROM generate_series(0,7) n JOIN features f ON f.bit=(1<<n)
        LEFT JOIN repeated r ON f.bit=r.bit)
)::text;
