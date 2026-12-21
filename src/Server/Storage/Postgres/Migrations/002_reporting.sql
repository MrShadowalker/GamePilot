CREATE INDEX snapshots_day ON gamepilot.snapshots(day);
CREATE INDEX snapshots_version ON gamepilot.snapshots(source,version,day)
    INCLUDE (installation,eligible,attempted,succeeded,failed);
