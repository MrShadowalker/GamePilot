CREATE TABLE IF NOT EXISTS gp_identity.plugin_preferences(
    subject uuid NOT NULL REFERENCES gp_identity.accounts(subject) ON DELETE CASCADE,
    plugin varchar(48) NOT NULL,
    alias uuid NOT NULL UNIQUE DEFAULT gen_random_uuid(),
    revision bigint NOT NULL CHECK(revision>0),
    settings jsonb NOT NULL CHECK(jsonb_typeof(settings)='object'),
    PRIMARY KEY(subject,plugin)
);
REVOKE ALL ON gp_identity.plugin_preferences FROM PUBLIC,gp_backup,gp_runtime;
GRANT SELECT,INSERT(subject,plugin,revision,settings),UPDATE(revision,settings)
    ON gp_identity.plugin_preferences TO gp_runtime;
