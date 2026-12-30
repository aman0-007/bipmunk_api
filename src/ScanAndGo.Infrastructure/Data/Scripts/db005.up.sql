-- Performance indexes for admin orders, case-insensitive category filtering, and trigram product search,
-- plus removal of redundant indexes/constraints identified during audit.

CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- Admin order pagination (unfiltered and filtered by Status)
CREATE INDEX IF NOT EXISTS ix_orders_created
    ON Orders (CreatedAt DESC, Id DESC);

CREATE INDEX IF NOT EXISTS ix_orders_status_created
    ON Orders (Status, CreatedAt DESC, Id DESC);

-- Functional index matching ProductRepository LOWER(Category) = LOWER(@Category)
CREATE INDEX IF NOT EXISTS ix_products_active_store_lower_category_name
    ON Products (IsActive, StoreId, LOWER(Category), Name ASC, Id ASC);

-- Trigram GIN indexes accelerating ILIKE '%term%' product search
CREATE INDEX IF NOT EXISTS ix_products_name_trgm
    ON Products USING GIN (Name gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_products_barcode_trgm
    ON Products USING GIN (Barcode gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_products_category_trgm
    ON Products USING GIN (Category gin_trgm_ops);

-- Drop redundant constraint/index covered by uq_users_email_lower and uq_order_items_order_product
ALTER TABLE Users DROP CONSTRAINT IF EXISTS uq_users_email;
DROP INDEX IF EXISTS ix_order_items_order_id;
