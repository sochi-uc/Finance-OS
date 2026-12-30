# Roadmap

## v2 — Platform rebuild ✅
- .NET 10 Clean Architecture API with exact `decimal` money, atomic commands and optimistic concurrency.
- Identity sessions, per-agent hashed API keys (read-only scope) and full OWASP hardening (see SECURITY.md).
- React 19 + TypeScript Liquid Glass UI: overview, investments, cash, budget, research, journal, settings.
- Live sync over Server-Sent Events, ⌘K command palette, privacy mode, v1 data import.

## v2.1 — Runs itself ✅
- NGX and US prices, index, dollar rate and news refresh on their own.
- Bank alerts and statements file themselves from Gmail (read-only).
- Bank card accounts, new sign-in page, and every setting editable in the app.

## v2.2: The wallet ✅
- Accounts as a stack of bank cards with amounts beside them, on Overview and Money.
- New layout throughout: top bar and phone tab bar, new type and colour, linkable sections, lists instead of tables on phones.
- Hidden amounts are dots, not a blur, and motion throughout: pages, cards, charts, figures, lists, dialogs.
- Built for the iPhone: swipeable sheets, pull to refresh, tabs that remember their place, clear loading, failed and offline states.
- One Add menu, a page for each position, search by everyday words, and one name for each thing.

## v2.3: It tells you ✅
- Notifications grouped by what matters first, a Today strip on Overview, and a dividends record the budget follows.
- Account numbers beside the cards, and payments you can drag to "to be paid back".

## Next
- **Dividends:** a calendar of announced payments.
- **Passkeys:** WebAuthn sign-in (Identity tables already in place).
- **Encrypted off-site backups** of `App_Data`.
- **Rebalancing simulator:** target weights vs actual, with suggested trades.
