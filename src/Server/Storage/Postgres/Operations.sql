-- Existing viewers retain read-only access. Only an owner can provision an admin.
ALTER TABLE gp_identity.accounts DROP CONSTRAINT IF EXISTS accounts_kind_check;
ALTER TABLE gp_identity.accounts ADD CONSTRAINT accounts_kind_check CHECK(kind IN ('viewer','player','admin'));
CREATE TABLE IF NOT EXISTS gp_identity.operations (
    seq bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    occurred timestamptz NOT NULL DEFAULT now(),
    actor text NOT NULL,
    subject text NOT NULL,
    action text NOT NULL CHECK(action IN ('enable','disable','revoke')),
    affected integer NOT NULL
);
GRANT SELECT ON gp_identity.operations TO gp_runtime;

CREATE OR REPLACE FUNCTION gp_identity.manage_player(text,bigint,text,bigint,text)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE
    changed integer := 0;
BEGIN
    PERFORM 1 FROM gp_identity.accounts
        WHERE name=$1 AND kind='admin' AND enabled AND generation=$2 FOR SHARE;
    IF NOT FOUND THEN RETURN false; END IF;
    UPDATE gp_identity.accounts
        SET enabled=($5 <> 'disable'), generation=generation+1
        WHERE name=$3 AND kind='player' AND generation=$4 AND password_hash<>''
        AND ((enabled AND $5 IN ('disable','revoke')) OR (NOT enabled AND $5='enable'));
    IF NOT FOUND THEN RETURN false; END IF;
    IF $5 <> 'enable' THEN
        UPDATE gp_identity.devices SET revoked=now()
            WHERE account=$3 AND revoked IS NULL AND expires>now();
        GET DIAGNOSTICS changed = ROW_COUNT;
    END IF;
    INSERT INTO gp_identity.operations(actor,subject,action,affected) VALUES ($1,$3,$5,changed);
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION gp_identity.manage_player(text,bigint,text,bigint,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION gp_identity.manage_player(text,bigint,text,bigint,text) TO gp_runtime;
