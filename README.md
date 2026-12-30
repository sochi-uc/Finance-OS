<div align="center">

<img src="web/public/icon-192.png" width="72" alt="" />

# Finance OS

**Your wealth, in one private place.**
Net worth · Naira & dollar portfolios · cash flow · research · a journal for every decision.

ASP.NET Core 10 · React 19 + TypeScript · SQLite · server-sent live sync

</div>

---

## What it does

- **Overview:** a greeting with the few things that matter today, net worth over time, then your accounts as a stack of bank cards with each amount beside its card. Open one and it slides out with its balance, the month's in and out and its latest payments. Below: positions with the day's move, where your money sits and news about what you own.
- **Investments:** NGX and US holdings with exact cost basis, P&L, weights, and buy/sell that settles against cash.
- **Money:** the same card stack, plus Naira cash and a dollar wallet you can fund and convert at your rate, with FX history and average dollar cost tracked. Import bank statements (UBA PDF, password-protected or not, or any bank's CSV). Every line is checked against the bank's printed totals before it is saved, then sorted into categories you can correct and teach. You get monthly in and out, where the money goes, regular payments, bank charges, a balance line, plain-language insights and a reconcile view that matches Finance OS cash to your accounts.
- **Notifications:** the bell (`N`) groups what needs you first: money due into your broker, subscriptions about to charge, spending above your usual, dividends that arrived and headlines worth reading about what you own. Swipe one away, or undo it.
- **Dividends:** what your shares really paid, by month, year and company, read from your bank lines. The budget's dividend income follows it.
- **Budget:** a monthly plan by category, savings rate and over-allocation warnings.
- **Markets:** NGX and US prices, the All-Share index and the dollar rate refresh by themselves, with business news matched to the companies you follow. Watchlist cards add your support-to-resistance range, thesis and plan, and say so when your levels no longer fit the price.
- **Bank email:** connect Gmail read-only and UBA, Access and OPay alerts and statements file themselves, locked PDFs included (save the account number and the password is worked out). Bamboo deposits credit the Bamboo card. Set it up under Settings > Email.
- **Journal:** notes, the full transaction ledger, and an activity feed showing who did what, including AI agents.
- **Live sync:** every open tab and device updates within a second (Server-Sent Events).
- **Privacy mode** (`H`) swaps every balance, amount, unit count, return and chart for dots of one fixed length. The figures leave the page entirely; public market prices stay. Press **⌘K** for any page or action.
- **Agents and scripts:** per-agent API keys, optionally read-only. See [docs/CLAUDE.md](docs/CLAUDE.md).
- Installable as a PWA, with a mobile tab bar and bottom-sheet dialogs on phones.
- An iPhone Home Screen and Lock Screen widget through Scriptable: [docs/widget/finance-os.js](docs/widget/finance-os.js).

## Run it

Requires the .NET 10 SDK and Node 20.19+.

```powershell
npm --prefix web install
```
```powershell
npm --prefix web run build
```
```powershell
dotnet run --project server/src/FinanceOs.Api --launch-profile http
```

Open **http://localhost:8787**, create an account, then set your balances or load the sample portfolio.

- **UI development:** `npm --prefix web run dev` (http://localhost:5174, proxies `/api`).
- **Tests:** `dotnet test server` (207 tests).
- **Docker:** `docker compose up -d --build` (chiseled non-root image, read-only filesystem; data in the `finance-data` volume).

## Operate it

| | |
|---|---|
| Deploy | `deploy/deploy.sh` on the server: pulls, builds `finance-os:<commit>`, starts it, waits for the health check and starts the previous image again if the new one never turns healthy. |
| Health | `GET /healthz` says the process is up. `GET /healthz/ready` checks the database, free disk and the age of the last backup, and returns JSON per check. Docker uses it through `dotnet FinanceOs.Api.dll --healthcheck`. |
| Backups | A verified SQLite copy (`VACUUM INTO`, then `quick_check`) every day and before every database migration, in `App_Data/backups`, newest 14 kept (`Backup__Keep`). Copy that folder off the server too. |
| Restore | Stop the container, copy the chosen `finance-*.db` over `App_Data/finance.db`, delete `finance.db-wal` and `finance.db-shm` if present, start again. |
| Automatic data | Prices and news need no keys. Turn them off with `Market__Enabled=false`, bank email with `Mail__Enabled=false`. Prices are the latest the exchanges publish, not tick by tick. |
| Logs | JSON lines in production, rotated by Docker at 10 MB × 3. |

### Moving from v1

Open the old app's `http://<host>:8787/api/state`, save the JSON, then go to **Settings → Import from Finance OS v1** in a fresh account. Balances, positions, budget, journal, FX history, trades and monthly snapshots all come across, each re-validated.

## Documentation

| | |
|---|---|
| [Architecture](docs/ARCHITECTURE.md) | Layers, command pipeline, data model, live sync, why .NET |
| [Security](docs/SECURITY.md) | v1 findings fixed, OWASP mapping with tests, production checklist |
| [Agent manual](docs/CLAUDE.md) | API keys and every endpoint, with examples |
| [Investment playbook](docs/INVESTMENT_PLAYBOOK.md) | Strategy notes |
| [Design standard](docs/APPLE_DESIGN_STANDARD.md) | Visual and motion principles |
