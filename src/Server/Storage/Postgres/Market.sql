CREATE SCHEMA IF NOT EXISTS gp_market;
REVOKE ALL ON SCHEMA gp_market FROM PUBLIC,gp_backup,gp_runtime;
GRANT USAGE ON SCHEMA gp_market TO gp_runtime;
CREATE TABLE IF NOT EXISTS gp_market.developers(
  subject uuid PRIMARY KEY REFERENCES gp_identity.accounts(subject),
  code uuid UNIQUE NOT NULL DEFAULT gen_random_uuid()
);
CREATE TABLE IF NOT EXISTS gp_market.packages(
  ticket uuid PRIMARY KEY,
  developer uuid NOT NULL REFERENCES gp_market.developers(code),
  plugin text NOT NULL,
  version text NOT NULL,
  fingerprint text NOT NULL,
  digest text NOT NULL,
  sha text UNIQUE NOT NULL,
  info jsonb NOT NULL,
  payload bytea NOT NULL CHECK(octet_length(payload) BETWEEN 1 AND 16777216),
  status text NOT NULL DEFAULT 'pending' CHECK(status IN ('pending','published','rejected','withdrawn','removed','revoked')),
  created timestamptz NOT NULL DEFAULT now(),
  changed timestamptz NOT NULL DEFAULT now(),
  UNIQUE(fingerprint,digest)
);
CREATE UNIQUE INDEX IF NOT EXISTS market_live ON gp_market.packages(lower(plugin),version)
  WHERE status IN ('published','removed');
CREATE TABLE IF NOT EXISTS gp_market.reservations(
  plugin text NOT NULL,
  version text NOT NULL,
  fingerprint text NOT NULL,
  PRIMARY KEY(plugin,version)
);
CREATE TABLE IF NOT EXISTS gp_market.revocations(
  fingerprint text PRIMARY KEY,
  revoked timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS gp_market.history(
  ticket uuid NOT NULL REFERENCES gp_market.packages(ticket),
  actor uuid NOT NULL REFERENCES gp_identity.accounts(subject),
  action text NOT NULL,
  reason text NOT NULL CHECK(length(reason)<=400),
  recorded timestamptz NOT NULL DEFAULT clock_timestamp()
);
CREATE INDEX IF NOT EXISTS market_audit ON gp_market.history(ticket,recorded);
REVOKE ALL ON ALL TABLES IN SCHEMA gp_market FROM PUBLIC,gp_backup,gp_runtime;
GRANT SELECT,INSERT(plugin,version,fingerprint) ON gp_market.reservations TO gp_runtime;
GRANT SELECT,INSERT(fingerprint) ON gp_market.revocations TO gp_runtime;
GRANT SELECT,INSERT(subject) ON gp_market.developers TO gp_runtime;
GRANT SELECT,INSERT(ticket,developer,plugin,version,fingerprint,digest,sha,info,payload),UPDATE(status,changed)
  ON gp_market.packages TO gp_runtime;
GRANT SELECT,INSERT(ticket,actor,action,reason) ON gp_market.history TO gp_runtime;
