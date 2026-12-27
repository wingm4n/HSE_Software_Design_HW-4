CREATE TABLE IF NOT EXISTS accounts (
    user_id UUID PRIMARY KEY,
    balance NUMERIC(18,2) NOT NULL DEFAULT 0 CHECK (balance >= 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS deposits (
    id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES accounts(user_id),
    amount NUMERIC(18,2) NOT NULL CHECK (amount > 0),
    balance_after NUMERIC(18,2) NOT NULL,
    idempotency_key VARCHAR(100),
    created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE(user_id, idempotency_key)
);

CREATE TABLE IF NOT EXISTS inbox_messages (
    message_id UUID PRIMARY KEY,
    order_id UUID NOT NULL,
    user_id UUID NOT NULL,
    amount NUMERIC(18,2) NOT NULL CHECK (amount > 0),
    received_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    processed_at TIMESTAMPTZ,
    attempts INT NOT NULL DEFAULT 0,
    next_attempt_at TIMESTAMPTZ NOT NULL DEFAULT now(),
    last_error TEXT,
    failed_at TIMESTAMPTZ
);
CREATE INDEX IF NOT EXISTS pending_inbox ON inbox_messages(next_attempt_at)
    WHERE processed_at IS NULL AND failed_at IS NULL;

CREATE TABLE IF NOT EXISTS payments (
    order_id UUID PRIMARY KEY,
    user_id UUID NOT NULL,
    amount NUMERIC(18,2) NOT NULL CHECK (amount > 0),
    result TEXT CHECK (result IN ('Succeeded','InsufficientFunds','AccountNotFound')),
    processed_at TIMESTAMPTZ NOT NULL DEFAULT now()
);
