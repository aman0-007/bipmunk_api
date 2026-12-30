CREATE TABLE IF NOT EXISTS Users (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    Email VARCHAR(255) NOT NULL,
    PasswordHash VARCHAR(255) NOT NULL,
    Role VARCHAR(50) NOT NULL CHECK (Role IN ('Admin', 'Shopper')),
    CreatedAt TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_users_email UNIQUE (Email)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_users_email_lower
    ON Users (LOWER(Email));

CREATE TABLE IF NOT EXISTS Products (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    Barcode VARCHAR(255) NOT NULL,
    Name VARCHAR(255) NOT NULL,
    Price DECIMAL(18,2) NOT NULL CHECK (Price >= 0),
    StockQuantity INT NOT NULL CHECK (StockQuantity >= 0),
    CreatedAt TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT uq_products_barcode UNIQUE (Barcode)
);

CREATE TABLE IF NOT EXISTS Orders (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    UserId UUID NOT NULL REFERENCES Users(Id) ON DELETE RESTRICT,
    TotalAmount DECIMAL(18,2) NOT NULL CHECK (TotalAmount >= 0),
    Status VARCHAR(50) NOT NULL CHECK (Status IN ('Pending', 'Completed', 'Cancelled')),
    IdempotencyKey VARCHAR(100) NULL,
    CreatedAt TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS ix_orders_user_created
    ON Orders (UserId, CreatedAt DESC, Id DESC);

CREATE UNIQUE INDEX IF NOT EXISTS uq_orders_user_idempotency
    ON Orders (UserId, IdempotencyKey)
    WHERE IdempotencyKey IS NOT NULL;

CREATE TABLE IF NOT EXISTS OrderItems (
    Id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    OrderId UUID NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE,
    ProductId UUID NOT NULL REFERENCES Products(Id) ON DELETE RESTRICT,
    Quantity INT NOT NULL CHECK (Quantity > 0),
    UnitPrice DECIMAL(18,2) NOT NULL CHECK (UnitPrice >= 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_order_items_order_product
    ON OrderItems (OrderId, ProductId);

CREATE INDEX IF NOT EXISTS ix_order_items_order_id
    ON OrderItems (OrderId);

CREATE INDEX IF NOT EXISTS ix_order_items_product_id
    ON OrderItems (ProductId);