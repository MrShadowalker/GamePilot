ALTER TABLE gp_identity.accounts ADD COLUMN IF NOT EXISTS subject uuid NOT NULL DEFAULT gen_random_uuid();
CREATE UNIQUE INDEX IF NOT EXISTS account_subject ON gp_identity.accounts(subject);
CREATE TABLE IF NOT EXISTS gp_identity.wechat(
    account text PRIMARY KEY REFERENCES gp_identity.accounts(name) ON DELETE CASCADE,
    identity_hash bytea UNIQUE NOT NULL
);
REVOKE ALL ON gp_identity.wechat FROM PUBLIC,gp_backup,gp_runtime;
GRANT SELECT,INSERT,DELETE ON gp_identity.wechat TO gp_runtime;
CREATE OR REPLACE FUNCTION gp_identity.forget_wechat()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
    DELETE FROM gp_identity.wechat WHERE account=OLD.name;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION gp_identity.forget_wechat() FROM PUBLIC;
DROP TRIGGER IF EXISTS forget_wechat ON gp_identity.accounts;
CREATE TRIGGER forget_wechat AFTER UPDATE OF generation ON gp_identity.accounts
    FOR EACH ROW WHEN (OLD.generation IS DISTINCT FROM NEW.generation)
    EXECUTE FUNCTION gp_identity.forget_wechat();

CREATE TABLE IF NOT EXISTS gp_identity.outbox(
    id uuid PRIMARY KEY,
    digest bytea NOT NULL UNIQUE,
    payload bytea,
    created timestamptz NOT NULL DEFAULT now(),
    due timestamptz NOT NULL DEFAULT now(),
    attempts int NOT NULL DEFAULT 0,
    lease uuid,
    status text NOT NULL DEFAULT 'pending' CHECK(status IN ('pending','sending','sent','failed','obsolete'))
);
CREATE INDEX IF NOT EXISTS mail_due ON gp_identity.outbox(due) WHERE payload IS NOT NULL;
REVOKE ALL ON gp_identity.outbox FROM PUBLIC,gp_backup,gp_runtime;
GRANT INSERT(id,digest,payload),SELECT,UPDATE(lease,due,status,payload) ON gp_identity.outbox TO gp_runtime;

CREATE OR REPLACE FUNCTION gp_identity.next_mail(uuid)
RETURNS TABLE(job uuid,body bytea,attempt int)
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
    DELETE FROM gp_identity.challenges WHERE issued<=now()-interval '15 minutes';
    DELETE FROM gp_identity.outbox WHERE created<now()-interval '7 days';
    UPDATE gp_identity.outbox o SET status='obsolete',payload=NULL,lease=NULL
      WHERE o.payload IS NOT NULL AND NOT EXISTS(SELECT FROM gp_identity.challenges c WHERE c.digest=o.digest);
    UPDATE gp_identity.outbox SET status='failed',payload=NULL,lease=NULL
      WHERE payload IS NOT NULL AND attempts>=6 AND due<=now();
    RETURN QUERY
    WITH pick AS (
        SELECT id FROM gp_identity.outbox WHERE payload IS NOT NULL AND due<=now() AND attempts<6
        ORDER BY due,id LIMIT 1 FOR UPDATE SKIP LOCKED
    )
    UPDATE gp_identity.outbox o SET status='sending',attempts=attempts+1,
        lease=$1,due=now()+interval '60 seconds' FROM pick
    WHERE o.id=pick.id RETURNING o.id,o.payload,o.attempts;
END $$;
REVOKE ALL ON FUNCTION gp_identity.next_mail(uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION gp_identity.next_mail(uuid) TO gp_runtime;
