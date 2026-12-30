# Architecture

Finance OS v2 is one deployable: an ASP.NET Core 10 API that also serves the React SPA. Browsers, scripts and AI agents all talk to the same origin and the same API.

```mermaid
flowchart LR
  subgraph Clients
    B[Browser SPA<br/>React 19 + TS] -->|HttpOnly SameSite=Strict cookie<br/>+ X-Finance-Client header| API
    A[Scripts / AI agents] -->|Authorization: Bearer fos_…<br/>hashed, scoped API key| API
    B <-.->|SSE /api/stream<br/>version numbers only| API
  end
  subgraph Server["FinanceOs.Api (one process)"]
    API[Minimal API endpoints<br/>auth · CSRF · CSP · rate limits] --> SVC[Application<br/>PortfolioService pipeline]
    SVC --> DOM[Domain<br/>Portfolio aggregate]
    SVC --> STORE[(IPortfolioStore)]
    STORE --> EF[Infrastructure<br/>EF Core + Identity]
    EF --> DB[(SQLite · WAL)]
    SVC --> HUB[ChangeHub → SSE]
  end
```

## Why this stack (and what changed from v1)

| Concern | v1 (Node/Fastify) | v2 | Why |
|---|---|---|---|
| Money arithmetic | JavaScript floats (`0.1 + 0.2 ≠ 0.3`) | C# `decimal`, explicit rounding (kobo/cents, 8 dp units) | A finance ledger must be exact |
| Atomicity | Several statements per trade, no transaction | One aggregate + one `SaveChanges` per command | A half-applied trade can't exist |
| Concurrency | Last write wins | Optimistic concurrency token on the portfolio → 409 | Two simultaneous buys can't both pass the same balance check |
| Reads | Unauthenticated (`GET /api/state` open to anyone) | Deny-by-default; every query scoped by owner | Your balances were public on the network |
| Writes | One shared `API_TOKEN`; open when unset; spoofable `x-actor` header | Identity cookie for humans; per-agent hashed API keys with read-only scope | Least privilege, real audit trail, revocable |
| Validation | Almost none (`+req.body.units`) | Domain invariants + allow-listed enums + unknown-field rejection | OWASP A03 / API6 |
| Frontend | 2,000 lines of string-built HTML (`innerHTML`) | React + TypeScript (strict), typed API client | Type safety; no HTML injection surface |

.NET was chosen over keeping Node for four reasons: native `decimal`, a battle-tested identity system (PBKDF2, lockout, security stamps), first-party SSE in .NET 10, and the owner's primary stack.

## Layers

| Project | Responsibility | Depends on |
|---|---|---|
| `FinanceOs.Domain` | `Portfolio` aggregate (balances, holdings, budget, research), every money rule and limit (`Rules`), append-only records (ledger, FX quotes, activity, notes, snapshots). `Banking/`: `Account`, `BankTransaction`, `StatementImport`, `CategoryRule`, `Categoriser` | nothing |
| `FinanceOs.Application` | `PortfolioService` command pipeline, wire contracts, allow-list parsing, dashboard read model, sample data, v1 importer. `Banking/`: `BankingService`, `StatementVerifier`, `CashflowAnalyzer`, `Reconciler`. `Markets/`: `MarketBoard`, name matching. `Mail/`: `MailService` (settings, Google sign-in), `MailSync` (one inbox check) | Domain |
| `FinanceOs.Infrastructure` | EF Core `FinanceDbContext` + Identity, `PortfolioStore`, `BankingStore`, `ApiKeyService`, `ChangeHub` (SSE fan-out). `Statements/`: PDF (UBA layout, generic table layout) and CSV readers. `Markets/`: price, index, rate and news sources plus their worker. `Mail/`: Gmail client, bank email parsers, secret sealing and their worker. `Operations/`: backups, health checks and the outbound network guard | Application |
| `FinanceOs.Api` | Host, endpoints, auth schemes and policies, security middleware, static SPA | Infrastructure |
| `FinanceOs.Tests` | Domain money rules, statement and email parsing, market feeds, cashflow analysis, HTTP-level security/behaviour tests (206) | Api |

## The command pipeline

Every write goes through the same path in `PortfolioService`:

```mermaid
sequenceDiagram
  participant C as Client
  participant E as Endpoint
  participant S as PortfolioService
  participant P as Portfolio (domain)
  participant D as Store / SQLite
  C->>E: POST /api/trades {side, ticker, units, price}
  E->>E: authenticate (cookie | key) · CSRF · rate limit · authorize "write"
  E->>S: TradeAsync(actor, request)
  S->>D: load portfolio by owner
  S->>P: Trade(...) — validate, settle cash, update position, Version++
  P-->>S: Change(summary, ledger entry)
  S->>D: append ledger + activity, refresh monthly snapshot
  S->>D: SaveChanges (UPDATE … WHERE Version = original)
  alt lost race
    D-->>S: 0 rows → 409 Conflict
  else ok
    S->>S: ChangeHub.Publish(owner, version)
    S-->>C: 200 full Dashboard
  end
```

Because every mutation returns the full dashboard, the client never computes balances itself. There is exactly one implementation of the money rules.

## Data model

- **Aggregate** (loaded whole, small): `Portfolios`, `Holdings`, `BudgetLines`, `Watchlist`.
- **Append-only history** (written alongside, read with limits): `Ledger`, `Activity`, `Notes`, `FxQuotes`, `NetWorthSnapshots` (one row per month, overwritten within the month).
- **Money**: `Accounts` (one small aggregate each, referenced by portfolio id, last 4 digits in the clear, the whole number sealed if the owner saves it), `BankTransactions` (append-only, unique per account by a fingerprint of date, amount, balance and narration), `StatementImports` (audit record of each upload and whether it added up), `CategoryRules` (payees the owner taught), `Repayments` (who owes the owner; outlives the payment and never moves a balance). A broker's emails carry no balance, so `BrokerBalance` works it out: the last statement that adds up plus every emailed movement since.
- **Security**: `AspNet*` Identity tables, `ApiKeys` (SHA-256 hash and prefix only).

## Money: from statement to insight

```mermaid
flowchart LR
  U[Upload PDF or CSV + password] --> G{Bulkhead: 2 imports at once}
  G --> R[Reader picks itself by file type<br/>UBA PDF via word coordinates, CSV by header names]
  R -->|ParsedStatement, bank-neutral| V[StatementVerifier<br/>running balance chain, totals, opening + in - out = closing]
  V --> C[Categoriser<br/>taught payees, then own transfers, then built-in rules]
  C --> D[Fingerprint dedupe<br/>re-importing is safe]
  D --> S[(BankTransactions + StatementImport)]
  S --> A[CashflowAnalyzer: months, categories, recurring, fees, insights]
  S --> Q[Reconciler: missing months, balance gaps, cash vs accounts]
```

- The readers are an anti-corruption layer: bank formats stop at `ParsedStatement`, so a new bank is one new `IStatementReader`.
- A statement that doesn't add up is still saved, flagged `Verified = false`, and listed under Reconcile with the reasons.
- A password typed with an upload opens the PDF in memory once. It is never stored or logged.
- Limits: 10 MB per file, 20 s parse timeout, 120 pages, 5,000 lines, a 1 s safety timeout per regex on input capped at 600 characters.
- Changing a category with "always" writes a `CategoryRule` and re-files that payee's earlier lines. Manual choices are never overwritten by rules.
- Writes publish an SSE `banking` event; the Money view refetches.

## Automatic data

Two background workers run inside the API process:

```mermaid
flowchart LR
  F[NGX · CNBC · ExchangeRate-API · news feeds] --> M[MarketWorker<br/>own interval and back-off per feed]
  M --> Q[(Quotes, closes, headlines)]
  M -->|if automatic prices are on| P[Portfolio prices and dollar rate]
  G[Gmail, read-only] --> W[MailWorker, every 5 min]
  W --> T{Fixed sender and<br/>signed by the bank?}
  T -->|alert| A[Transaction + balance]
  T -->|statement PDF| B[BankingService import<br/>replaces the alerts it covers]
  A --> C[Naira cash follows the accounts, if switched on]
  B --> C
```

- NGX refreshes every 10 min and US prices every 5 min while their market trades, every 2 h otherwise. News runs every 15 min, the searches for followed companies hourly.
- A failed feed backs off up to an hour and keeps its last good data, dated. Feeds don't block each other.
- Each email is recorded by id, so a check never files the same one twice. An alert and its later statement line become one transaction.
- What the workers may reach, and what the outside learns, is listed in [SECURITY.md](SECURITY.md#outbound-connections).

## Notices

`GET /api/notices` works everything out from what the app knows now (`Notices/NoticeBuilder.cs`, pure and tested), so nothing goes stale in a table. Only what the owner has seen or put away is stored (`NoticeMarks`).

- **Payments:** a known service charged at least twice, about a month apart, is expected again a month after the last one.
- **Spending and investing:** this month against the owner's own usual and plan. Where a rule of thumb is used, the notice names its source.
- **Ideas:** headlines matched to themes (oil, the naira, interest rates and so on) and to followed companies, ranked by how many publishers carry them, whether the shares are held, and age. These are rules, not a forecast, and the pane says so.
- **Dividends** come from bank lines only, so an email about the same payment never counts twice. Once one has arrived, the first income line in the budget named for dividends shows this month's real total.

## Real-time sync

`GET /api/stream` is a Server-Sent Events stream:

- It pushes only the new version number (`event: change`) and the names of what else changed (`banking`, `market`, `notices`), plus a 25 s heartbeat. Clients refetch through the normal authenticated API.
- No data travels over the stream, so it can't leak anything the API wouldn't.
- Each subscriber has a bounded, drop-oldest channel, with at most 8 streams per user.

## Frontend

```
web/src
├── api/          client.ts (fetch + CSRF header + ProblemDetails) · types.ts (mirrors Contracts.cs)
├── state/        usePortfolio (server-authoritative + SSE) · useMoney · useMarket · useMail · useNotices · actions (dialog bus, form errors) · prefs (theme, privacy, routing, hotkeys)
├── features/     Overview · Today · Notices · Dividends · Investments · Cash · Money (+ money/: Wallet, Transactions, Reconcile, dialogs, labels) · Budget · Research · Journal · Settings (+ settings/: BankEmail, MarketSettings, Security, Data) · dialogs · CommandPalette · Workspace · AuthScreen
├── ui/           BankCard · News · inputs (AmountInput, TickerInput, SecretInput, FileDrop, Switch) · Icon/BrandMark · Dialog/FormDialog (native <dialog>) · Select (listbox) · charts (Area, Donut, Sparkline, Range, FlowBars, Meter) · Toasts · Bits · Rows · motion
└── styles/       tokens (light-dark()) · base · parts (buttons, cards, rows) · shell (bars, page layout) · wallet · pages · forms-settings · motion · notices · touch
```

- **Look:** the bank cards are the only loud colour. Everything else is ink on a quiet surface, blue only for links, focus and charts. One typeface, Bricolage Grotesque (OFL, served by the app itself), chosen because it has a real ₦.
- **Navigation:** a top bar on wide screens and a tab bar on phones. Sections inside a page are links (`#/money/activity/<account>`), so the back button and bookmarks work.
- **The wallet** (`money/Wallet.tsx`, `styles/wallet.css`): cards lie in a stack of constant height and only transforms move, so opening one never shifts the page and can be interrupted halfway. Arrow keys walk through the cards.
- **Motion** (`styles/motion.css`, `ui/motion.tsx`): no library. CSS does the look and timing; the code adds what CSS can't: drawing charts when they are seen, counting figures, gliding rows, sliding the marker between links and letting a dialog finish closing. Only transform, opacity and clip-path move, apart from the two budget graphics. A counted figure always ends on the exact text the formatter wrote, hidden amounts never count, and the command menu has no motion. All of it is off under `prefers-reduced-motion`.
- **Springs:** `--spring` settles without overshoot and is the default for things that travel; `--spring-pop` is for small arrivals such as the bell's count. A swiped notice follows the finger and leaves at the speed it was thrown.
- **Phones** (`styles/touch.css`, `ui/touch.tsx`): nothing to tap is smaller than 44 by 44. Tabs remember their section and place; tapping the current one goes to the top. Sheets close with a swipe, sit above the keyboard, and ask first if something was typed. Pulling down refreshes. Hover styles only apply where there is a mouse.
- **States:** pressed, loading (placeholder shapes, `ui/Waiting.tsx`), empty, failed and offline each have a look and say so in words. The live stream reconnects by itself and re-reads what it missed; a reply cut off halfway counts as a failure, never as an empty answer.
- **Finding things:** the + opens one list of everything you can add (`features/AddMenu.tsx`). Search groups what you can do and where you can go, and knows other words for each. A chevron marks a row or figure that opens something.

## Upgrade path

- **Postgres:** swap `UseSqlite` for `UseNpgsql` and regenerate migrations.
- **Another bank:** add its addresses to `Banks.cs` and a parser to `BankMailReader`. A new PDF layout goes beside `TablePdfLayout`.
- **Passkeys:** ASP.NET Identity in .NET 10 ships WebAuthn passkey support (the `AspNetUserPasskeys` table already exists).
