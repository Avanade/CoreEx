-- CoreEx operations: create "products"."operation" and its indexes where they do not already exist. The system xmin column serves as the ETag.
-- CoreEx migrations are generated once and immutable. Deliver later table changes as a new migration.

CREATE SCHEMA IF NOT EXISTS "products";

CREATE TABLE IF NOT EXISTS "products"."operation" (
  "key_hash" BYTEA NOT NULL,
  "operation_id" UUID NOT NULL,
  "domain_name" TEXT NOT NULL,
  "tenant_id" TEXT NULL,
  "operation_name" TEXT NOT NULL,
  "instance_id" TEXT NOT NULL,
  "status" SMALLINT NOT NULL,
  "initiated_by" VARCHAR(256) NULL,
  "attempt" INTEGER NOT NULL DEFAULT 0,
  "claim_owner" VARCHAR(128) NULL,
  "claim_expires_on" TIMESTAMPTZ NULL,
  "cancel_requested_on" TIMESTAMPTZ NULL,
  "progress" VARCHAR(1000) NULL,
  "error_code" VARCHAR(100) NULL,
  "error_message" VARCHAR(1000) NULL,
  "result_location" VARCHAR(2000) NULL,
  "result_data" TEXT NULL,
  "created_on" TIMESTAMPTZ NOT NULL,
  "updated_on" TIMESTAMPTZ NOT NULL,
  "started_on" TIMESTAMPTZ NULL,
  "completed_on" TIMESTAMPTZ NULL,
  "abandon_after" TIMESTAMPTZ NULL,
  "purge_after" TIMESTAMPTZ NULL,
  "inactivity_ms" BIGINT NOT NULL,
  "retention_ms" BIGINT NOT NULL,
  CONSTRAINT "pk_operation" PRIMARY KEY ("key_hash"),
  CONSTRAINT "uq_operation_operation_id" UNIQUE ("operation_id"),
  CONSTRAINT "ck_operation_key_hash" CHECK (octet_length("key_hash") = 32),
  CONSTRAINT "ck_operation_status" CHECK ("status" BETWEEN 1 AND 7),
  CONSTRAINT "ck_operation_attempt" CHECK ("attempt" >= 0),
  CONSTRAINT "ck_operation_durations" CHECK ("inactivity_ms" > 0 AND "retention_ms" > 0)
);

CREATE INDEX IF NOT EXISTS "ix_operation_abandon_after" ON "products"."operation" ("abandon_after") WHERE "status" IN (1, 2, 3);
CREATE INDEX IF NOT EXISTS "ix_operation_purge_after" ON "products"."operation" ("purge_after") WHERE "status" IN (4, 5, 6, 7);
