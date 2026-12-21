-- Run as the owner in a dedicated GamePilot database.
DO $$
BEGIN
  EXECUTE format('REVOKE ALL ON DATABASE %I FROM PUBLIC',current_database());
  EXECUTE format('GRANT CONNECT ON DATABASE %I TO gp_runtime,gp_backup',current_database());
END $$;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON SCHEMA gamepilot FROM PUBLIC,gp_runtime,gp_backup;
REVOKE ALL ON ALL TABLES IN SCHEMA gamepilot FROM PUBLIC,gp_runtime,gp_backup;
GRANT USAGE ON SCHEMA gamepilot TO gp_runtime,gp_backup;
GRANT SELECT ON gamepilot.migrations,gamepilot.snapshots TO gp_runtime,gp_backup;
GRANT INSERT, UPDATE(revision,version,eligible,attempted,succeeded,failed,payload)
  ON gamepilot.snapshots TO gp_runtime;
CREATE OR REPLACE FUNCTION gamepilot.prune_expired() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
  DELETE FROM gamepilot.snapshots WHERE day < (now() AT TIME ZONE 'UTC')::date - 29;
$$;
REVOKE ALL ON FUNCTION gamepilot.prune_expired() FROM PUBLIC,gp_backup;
GRANT EXECUTE ON FUNCTION gamepilot.prune_expired() TO gp_runtime;
