-- Independent from the analytics-only dump. Applied by the owner on migrate and restore.
CREATE SCHEMA IF NOT EXISTS gp_identity;
CREATE TABLE IF NOT EXISTS gp_identity.binding (
    singleton boolean PRIMARY KEY CHECK(singleton),
    timeline text NOT NULL
);
INSERT INTO gp_identity.binding VALUES(true,left(pg_walfile_name(pg_current_wal_lsn()),8))
ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS gp_identity.accounts (
    name text PRIMARY KEY,
    kind text NOT NULL CHECK(kind IN ('viewer','player')),
    password_hash text NOT NULL,
    enabled boolean NOT NULL DEFAULT true,
    generation bigint NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS gp_identity.devices (
    id uuid PRIMARY KEY,
    account text NOT NULL REFERENCES gp_identity.accounts(name),
    label text NOT NULL,
    digest bytea NOT NULL UNIQUE CHECK(octet_length(digest)=32),
    issued timestamptz NOT NULL DEFAULT now(),
    expires timestamptz NOT NULL,
    revoked timestamptz
);
CREATE INDEX IF NOT EXISTS device_owner ON gp_identity.devices(account,issued);
REVOKE ALL ON SCHEMA gp_identity FROM PUBLIC,gp_runtime,gp_backup;
REVOKE ALL ON ALL TABLES IN SCHEMA gp_identity FROM PUBLIC,gp_runtime,gp_backup;
GRANT USAGE ON SCHEMA gp_identity TO gp_runtime;
GRANT SELECT ON gp_identity.binding,gp_identity.accounts,gp_identity.devices TO gp_runtime;
REVOKE UPDATE(revoked) ON gp_identity.devices FROM gp_runtime;
CREATE OR REPLACE FUNCTION gp_identity.revoke_device(uuid,text)
RETURNS boolean LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
    UPDATE gp_identity.devices SET revoked=now() WHERE id=$1 AND account=$2 AND revoked IS NULL RETURNING true
$$;
REVOKE ALL ON FUNCTION gp_identity.revoke_device(uuid,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION gp_identity.revoke_device(uuid,text) TO gp_runtime;
CREATE OR REPLACE FUNCTION gp_identity.issue(uuid,text,bytea,int,text,bigint)
RETURNS timestamptz LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
    INSERT INTO gp_identity.devices(id,account,label,digest,expires)
    SELECT $1,name,$2,$3,now()+make_interval(days=>$4)
    FROM gp_identity.accounts WHERE name=$5 AND enabled AND kind='player' AND generation=$6
        AND $4 BETWEEN 1 AND 90 FOR SHARE
    RETURNING expires
$$;
REVOKE ALL ON FUNCTION gp_identity.issue(uuid,text,bytea,int,text,bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION gp_identity.issue(uuid,text,bytea,int,text,bigint) TO gp_runtime;
