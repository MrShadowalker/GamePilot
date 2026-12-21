CREATE TABLE IF NOT EXISTS gp_identity.profiles(
    subject uuid PRIMARY KEY REFERENCES gp_identity.accounts(subject) ON DELETE CASCADE,
    revision bigint NOT NULL CHECK(revision>0),
    nickname text NOT NULL CHECK(length(nickname) BETWEEN 1 AND 24),
    avatar bytea CHECK(octet_length(avatar)=4800),
    driver_name text,
    goal text,
    CHECK ((driver_name IS NULL)=(goal IS NULL)),
    CHECK (length(driver_name) BETWEEN 1 AND 24 AND length(goal)<=60)
);
REVOKE ALL ON gp_identity.profiles FROM PUBLIC,gp_backup,gp_runtime;
GRANT SELECT,INSERT,UPDATE(revision,nickname,avatar,driver_name,goal) ON gp_identity.profiles TO gp_runtime;
