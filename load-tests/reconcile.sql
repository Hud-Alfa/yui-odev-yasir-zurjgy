-- Yük sonrası mutabakat; postgres rolüyle çalışır, yalnızca okur. Her satırda ok = t olmalı.
\set ON_ERROR_STOP on

SELECT 'ledger debit total = credit total' AS check,
       sum(amount) FILTER (WHERE direction = 'Debit') AS a, sum(amount) FILTER (WHERE direction = 'Credit') AS b,
       coalesce(sum(amount) FILTER (WHERE direction = 'Debit'), 0) = coalesce(sum(amount) FILTER (WHERE direction = 'Credit'), 0) AS ok
FROM ledger_entries;

-- Her müşteri hesabında bakiye = alacak - borç.
SELECT 'accounts whose balance differs from the ledger' AS check, count(*) AS a, 0 AS b, count(*) = 0 AS ok
FROM accounts ac
LEFT JOIN (SELECT account_id,
                  sum(CASE direction WHEN 'Credit' THEN amount ELSE -amount END) AS net
           FROM ledger_entries GROUP BY account_id) l ON l.account_id = ac.id
WHERE ac.kind = 'Customer' AND ac.balance <> coalesce(l.net, 0);

-- Son defter satırının balance_after değeri hesap bakiyesine eşit olmalı.
SELECT 'accounts whose last ledger row differs from the balance' AS check, count(*) AS a, 0 AS b, count(*) = 0 AS ok
FROM accounts ac
JOIN LATERAL (SELECT balance_after FROM ledger_entries WHERE account_id = ac.id ORDER BY account_version DESC LIMIT 1) last ON true
WHERE ac.kind = 'Customer' AND last.balance_after <> ac.balance;

-- Para yaratılmadı veya yok olmadı: bakiyeler toplamı = başarılı yüklemeler - çekmeler.
WITH totals AS (
    SELECT (SELECT coalesce(sum(balance), 0) FROM accounts WHERE kind = 'Customer') AS balances,
           (SELECT coalesce(sum(amount) FILTER (WHERE type = 'Deposit'), 0) - coalesce(sum(amount) FILTER (WHERE type = 'Withdrawal'), 0)
            FROM transactions WHERE status = 'Succeeded') AS flow)
SELECT 'customer balances = deposits - withdrawals' AS check, balances AS a, flow AS b, balances = flow AS ok FROM totals;

SELECT 'transactions still Pending' AS check, count(*) AS a, 0 AS b, count(*) = 0 AS ok
FROM transactions WHERE status = 'Pending';

SELECT 'succeeded transactions without exactly two ledger rows' AS check, count(*) AS a, 0 AS b, count(*) = 0 AS ok
FROM transactions t
WHERE t.status = 'Succeeded' AND (SELECT count(*) FROM ledger_entries l WHERE l.transaction_id = t.id) <> 2;

SELECT type, status, coalesce(error_code, '-') AS error_code, count(*) FROM transactions GROUP BY 1, 2, 3 ORDER BY 1, 2, 3;
