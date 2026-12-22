CREATE SEQUENCE IF NOT EXISTS gp_market.catalog_serial;
GRANT USAGE ON SEQUENCE gp_market.catalog_serial TO gp_runtime;
CREATE TABLE IF NOT EXISTS gp_market.rotations(
  developer uuid NOT NULL REFERENCES gp_market.developers(code),
  previous text PRIMARY KEY,
  successor text UNIQUE NOT NULL,
  issued timestamptz NOT NULL,
  proof jsonb NOT NULL,
  recorded timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE gp_market.packages ADD COLUMN IF NOT EXISTS checks jsonb;
ALTER TABLE gp_market.packages ADD COLUMN IF NOT EXISTS receipt jsonb;
ALTER TABLE gp_market.packages ADD COLUMN IF NOT EXISTS size integer;
UPDATE gp_market.packages SET size=octet_length(payload) WHERE size IS NULL;
ALTER TABLE gp_market.packages ALTER COLUMN payload DROP NOT NULL;
ALTER TABLE gp_market.packages ADD COLUMN IF NOT EXISTS external_blob boolean NOT NULL DEFAULT false;
ALTER TABLE gp_market.packages ADD COLUMN IF NOT EXISTS purged timestamptz;
REVOKE ALL ON gp_market.rotations FROM PUBLIC,gp_backup,gp_runtime;
GRANT SELECT,INSERT(developer,previous,successor,issued,proof) ON gp_market.rotations TO gp_runtime;
GRANT INSERT(checks,size,external_blob),UPDATE(receipt) ON gp_market.packages TO gp_runtime;
GRANT UPDATE(fingerprint) ON gp_market.reservations TO gp_runtime;
CREATE OR REPLACE FUNCTION gp_market.retire(t uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
BEGIN
  UPDATE gp_market.packages SET payload=NULL,purged=now()
    WHERE ticket=t AND purged IS NULL AND status IN ('withdrawn','rejected','removed','revoked')
    AND changed < now()-interval '30 days';
  RETURN FOUND;
END $$;
REVOKE ALL ON FUNCTION gp_market.retire(uuid) FROM PUBLIC,gp_backup;
GRANT EXECUTE ON FUNCTION gp_market.retire(uuid) TO gp_runtime;
