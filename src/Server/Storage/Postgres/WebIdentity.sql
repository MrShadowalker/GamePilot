-- Public registration completes only after proof of mailbox ownership.
ALTER TABLE gp_identity.accounts ADD COLUMN IF NOT EXISTS email text UNIQUE;
ALTER TABLE gp_identity.accounts ADD COLUMN IF NOT EXISTS verified_at timestamptz;
CREATE TABLE IF NOT EXISTS gp_identity.challenges(
    email text PRIMARY KEY,
    purpose text NOT NULL CHECK(purpose IN ('verify','reset')),
    digest bytea NOT NULL UNIQUE CHECK(octet_length(digest)=32),
    issued timestamptz NOT NULL DEFAULT now(),
    generation bigint
);
CREATE INDEX IF NOT EXISTS challenge_time ON gp_identity.challenges(issued);
CREATE TABLE IF NOT EXISTS gp_identity.sessions(
    id uuid PRIMARY KEY,
    digest bytea UNIQUE NOT NULL CHECK(octet_length(digest)=32),
    account text NOT NULL REFERENCES gp_identity.accounts(name),
    generation bigint NOT NULL,
    started timestamptz NOT NULL DEFAULT now(),
    seen timestamptz NOT NULL DEFAULT now(),
    expires timestamptz NOT NULL DEFAULT (now()+interval '7 days')
);
CREATE INDEX IF NOT EXISTS session_owner ON gp_identity.sessions(account,started);
CREATE INDEX IF NOT EXISTS session_idle ON gp_identity.sessions(seen);
REVOKE ALL ON gp_identity.sessions,gp_identity.challenges FROM PUBLIC,gp_runtime,gp_backup;
GRANT SELECT,DELETE ON gp_identity.sessions TO gp_runtime;
GRANT INSERT(id,digest,account,generation),UPDATE(seen) ON gp_identity.sessions TO gp_runtime;

CREATE OR REPLACE FUNCTION gp_identity.challenge(text,text,bytea)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE g bigint;
BEGIN
    DELETE FROM gp_identity.challenges WHERE issued<=now()-interval '15 minutes';
    SELECT generation INTO g FROM gp_identity.accounts
        WHERE email=$1 AND verified_at IS NOT NULL AND enabled AND kind='player';
    IF ($2='reset' AND g IS NULL) OR ($2='verify' AND EXISTS(
        SELECT FROM gp_identity.accounts WHERE email=$1)) THEN RETURN false; END IF;
    INSERT INTO gp_identity.challenges AS old(email,purpose,digest,generation)
        VALUES($1,$2,$3,g) ON CONFLICT(email) DO UPDATE
        SET purpose=$2,digest=$3,issued=now(),generation=g
        WHERE old.issued<now()-interval '60 seconds' OR old.purpose<>$2;
    RETURN FOUND;
END $$;

CREATE OR REPLACE FUNCTION gp_identity.complete(text,bytea,text,text)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE proof gp_identity.challenges%ROWTYPE;
DECLARE subject text;
BEGIN
    DELETE FROM gp_identity.challenges WHERE purpose=$1 AND digest=$2
        AND issued>now()-interval '15 minutes' RETURNING * INTO proof;
    IF NOT FOUND THEN RETURN false; END IF;
    IF $1='verify' THEN
        INSERT INTO gp_identity.accounts(name,kind,password_hash,email,verified_at)
            VALUES($3,'player',$4,proof.email,now());
        RETURN true;
    END IF;
    UPDATE gp_identity.accounts SET password_hash=$4,generation=generation+1
        WHERE email=proof.email AND kind='player' AND enabled AND generation=proof.generation
        RETURNING name INTO subject;
    IF NOT FOUND THEN RETURN false; END IF;
    DELETE FROM gp_identity.sessions WHERE account=subject;
    UPDATE gp_identity.devices SET revoked=now() WHERE account=subject AND revoked IS NULL;
    RETURN true;
END $$;
REVOKE ALL ON FUNCTION gp_identity.challenge(text,text,bytea),gp_identity.complete(text,bytea,text,text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION gp_identity.challenge(text,text,bytea),gp_identity.complete(text,bytea,text,text) TO gp_runtime;
