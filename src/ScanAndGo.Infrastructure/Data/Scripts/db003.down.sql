DROP INDEX IF EXISTS ix_audit_logs_action;
DROP INDEX IF EXISTS ix_audit_logs_entity;
DROP INDEX IF EXISTS ix_audit_logs_created;
DROP TABLE IF EXISTS AuditLogs;

DROP INDEX IF EXISTS ix_orders_store_created;
ALTER TABLE Orders
    DROP COLUMN IF EXISTS ExitedAt,
    DROP COLUMN IF EXISTS StoreId,
    DROP COLUMN IF EXISTS DiscountAmount,
    DROP COLUMN IF EXISTS TaxAmount,
    DROP COLUMN IF EXISTS SubtotalAmount;

DROP INDEX IF EXISTS ix_products_active_store_category_name;
ALTER TABLE Products
    DROP COLUMN IF EXISTS UpdatedAt,
    DROP COLUMN IF EXISTS StoreId,
    DROP COLUMN IF EXISTS IsActive,
    DROP COLUMN IF EXISTS Category;

DROP TABLE IF EXISTS Stores;
