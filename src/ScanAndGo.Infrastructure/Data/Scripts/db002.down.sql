DROP INDEX IF EXISTS uq_orders_payment_reference;

ALTER TABLE Orders
    DROP COLUMN IF EXISTS PaidAt,
    DROP COLUMN IF EXISTS PaymentReference;
