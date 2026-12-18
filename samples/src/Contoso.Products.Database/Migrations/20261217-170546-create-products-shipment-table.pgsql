-- Create table: "products"."shipment"

CREATE TABLE "products"."shipment" (
  "shipment_id" VARCHAR(50) NOT NULL PRIMARY KEY, -- order identifier (which is also the originating basket/stock-reservation reference).
  "shipment_status_code" VARCHAR(50) NOT NULL,
  "shipping_address_json" JSONB NULL,
  "items_json" JSONB NOT NULL,
  "tracking_number" VARCHAR(100) NULL,
  "cancel_reason" VARCHAR(500) NULL,
  "reply_context_json" JSONB NULL, -- the deferred command reply context; the reply is published (via the outbox) when the shipment is dispatched or cancelled.
  "created_by" VARCHAR(250) NULL,
  "created_on" TIMESTAMPTZ NULL,
  "updated_by" VARCHAR(250) NULL,
  "updated_on" TIMESTAMPTZ NULL
);

CREATE INDEX "ix_products_shipment_status" ON "products"."shipment" ("shipment_status_code");
