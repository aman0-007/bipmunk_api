ALTER TABLE Orders
    ADD COLUMN IF NOT EXISTS PaymentReference VARCHAR(128) NULL,
    ADD COLUMN IF NOT EXISTS PaidAt TIMESTAMPTZ NULL;

CREATE UNIQUE INDEX IF NOT EXISTS uq_orders_payment_reference
    ON Orders (PaymentReference)
    WHERE PaymentReference IS NOT NULL;
