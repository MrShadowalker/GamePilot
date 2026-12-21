-- Run once as administrator on a fresh dedicated cluster. Set SCRAM passwords separately.
BEGIN;
CREATE ROLE gp_owner LOGIN;
CREATE ROLE gp_runtime LOGIN;
CREATE ROLE gp_backup LOGIN;
CREATE ROLE gp_physical LOGIN REPLICATION;
COMMIT;
