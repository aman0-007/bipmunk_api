-- Restore redundant constraint/index dropped in db005.up.sql and drop added performance indexes.

CREATE INDEX IF NOT EXISTS ix_order_items_order_id
    ON OrderItems (OrderId);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'uq_users_email'
    ) THEN
        ALTER TABLE Users ADD CONSTRAINT uq_users_email UNIQUE (Email);
    END IF;
END $$;

DROP INDEX IF EXISTS ix_products_category_trgm;
DROP INDEX IF EXISTS ix_products_barcode_trgm;
DROP INDEX IF EXISTS ix_products_name_trgm;
DROP INDEX IF EXISTS ix_products_active_store_lower_category_name;
DROP INDEX IF EXISTS ix_orders_status_created;
DROP INDEX IF EXISTS ix_orders_created;
