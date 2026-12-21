CREATE TABLE gamepilot.snapshots (
    source text NOT NULL CHECK (source IN ('lab','demo')),
    day date NOT NULL,
    installation uuid NOT NULL CHECK (installation <> '00000000-0000-0000-0000-000000000000'),
    revision bigint NOT NULL CHECK (revision > 0),
    version varchar(24) NOT NULL,
    eligible smallint NOT NULL CHECK (eligible BETWEEN 1 AND 255),
    attempted smallint NOT NULL CHECK (attempted BETWEEN 1 AND 255),
    succeeded smallint NOT NULL CHECK (succeeded BETWEEN 0 AND 255),
    failed smallint NOT NULL CHECK (failed BETWEEN 0 AND 255),
    payload jsonb NOT NULL CHECK (jsonb_typeof(payload)='object'),
    PRIMARY KEY (source, day, installation),
    CHECK ((attempted & eligible) = attempted),
    CHECK ((succeeded & attempted) = succeeded),
    CHECK ((failed & attempted) = failed)
);
