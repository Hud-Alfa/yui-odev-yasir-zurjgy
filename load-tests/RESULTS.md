# Load test results

Two short transfer scenarios against the release images (API in Production mode, PostgreSQL 18), measured on one machine. These are local measurements from a single run each, not a capacity claim.

## Setup

- Hardware: Windows 11 Pro, Docker Desktop 29.7.2 (Compose 5.4.0) with 16 logical CPUs and 3.66 GiB memory for the Docker VM. The CPU model was not recorded; an earlier PBKDF2 measurement in this project was taken on an i5-12500H with 16 logical CPUs, which is the same machine class (not verified for this run). The machine was not otherwise idle: an editor and other Docker work were open.
- Stack: `compose.release.yaml` plus `load-tests/compose.load.yaml`, project `paysync-load`, own database volume (removed afterwards). API limited to 1 GiB, the database container had no limit. k6 2.4.0 ran in a container on the same Docker network, so the numbers include no real network.
- Rate limits: raised to 100000 per minute (`RateLimits__PerIpPerMinute`, `RateLimits__PerUserPerMinute`) in `compose.load.yaml` only. With the release defaults (10 per IP and 30 per user per minute) the run would measure the limiter, not the transfer path. The release stack keeps the defaults.
- Data: 41 synthetic customers (`*@load.example.test`, no real personal data), one TRY account each, 10,000.00 TRY seeded per account by a deposit, 1.00 TRY per transfer. 40 of them send; one is the hot account. Users, PINs and passwords are created through the real API and Mailpit flow in `setup()`; passwords are random per run and not stored.
- Scenarios, 40 virtual users each, closed loop (no think time), 120 s each, one after the other:
  - `scattered`: every user sends to a random other user's account.
  - `hot`: every user sends to the same one account (lock contention on its row).
- One transfer is two requests: `POST /api/v1/transfers/authorizations`, then `POST /api/v1/payment-authorizations/{id}/confirm` with the PIN.
- Command (repository root, PowerShell): `.\load-tests\run.ps1 -Users 40 -Seconds 120`

## Results (run of 2 Dec 2026)

Latency is the time of one whole transfer (authorize and confirm). k6 reports the median, so p50 is the median. Transfers per second is the successful count divided by the 120 s of the scenario (k6's own `/s` column divides by the whole test time and is not used).

| Scenario | Successful | Failed | Error rate | Transfers/s | p50 | p95 | p99 | Max |
|---|---|---|---|---|---|---|---|---|
| scattered | 3,616 | 0 | 0 % | 30.1 | 1.23 s | 2.39 s | 3.13 s | 4.25 s |
| hot account | 3,008 | 8 | 0.27 % | 25.1 | 1.03 s | 4.32 s | 7.19 s | 10.74 s |

Per request, both scenarios together: authorize p50 41 ms, p95 296 ms, p99 624 ms; confirm p50 1.07 s, p95 3.36 s, p99 5.53 s.

All 8 failures were in the hot scenario and were `503 TEMPORARILY_UNAVAILABLE` on confirm (the longest took 10.7 s). The database recorded each as a `Pending` transfer right after the load; the recovery job turned all 8 into `Failed` with `PROCESSING_TIMEOUT` within the 170 s the script waits. Money did not move for them.

An earlier identical run (before the script waited for recovery and logged failures) gave 3,576 successful scattered transfers and 3,172 successful hot transfers with 7 failures, so the figures above are repeatable within a few percent on this machine.

## Reconciliation after the load

`load-tests/reconcile.sql` runs as the `postgres` role after recovery. All checks passed:

- Ledger debits equal ledger credits (416,624.00 TRY).
- Every customer account balance equals its credits minus debits, and the last ledger row's `balance_after` equals the balance.
- The sum of customer balances equals successful deposits minus withdrawals (410,000.00 TRY): no money was created or lost.
- No `Pending` transaction is left; every succeeded transaction has exactly two ledger rows.
- Transactions in the database: 41 deposits succeeded, 6,624 transfers succeeded (3,616 + 3,008, equal to what k6 counted), 8 transfers failed with `PROCESSING_TIMEOUT` (equal to the 8 failures k6 saw).

## What the numbers say

- The API process is the limit, not the database. During a 40-user scattered run one `docker stats` sample showed the API container at about 1,250 % CPU (of 1,600 %) and the database at about 110 %. This is one sample.
- Confirm is the slow request. With one user (hot scenario, run of 20 s) confirm had a p50 of 140 ms and authorize 3 ms, so the PIN check, which hashes with PBKDF2 at the same iteration count as passwords (decision K20), is the likely cost. With 40 users confirm queues for CPU and rises to a p50 of about 1 s. That the hash is the whole cause was not verified by profiling.
- No change was made. The hash cost is a deliberate security setting, not a bug, and no index or query was found to be the bottleneck, so no migration M6 was needed. The extra CPU per transfer compared with one hash was not investigated.

## Not measured

- Longer runs, other user counts, more than one API instance, a database on separate hardware, cold caches, write cost of the ledger triggers on their own, and real network latency.
- The test uses one transfer amount and a fixed PIN for all users.
- The first run's results are from this machine only; repeat with `run.ps1` on yours before quoting any number.
