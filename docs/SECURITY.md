# Security

Every control below maps to the [OWASP Top 10:2025](https://owasp.org/Top10/2025/) and the OWASP API Security Top 10 (API numbers). Tests live in `server/tests/FinanceOs.Tests`.

## v1 findings this release fixes

| # | v1 issue | Risk | v2 |
|---|---|---|---|
| 1 | `GET /api/state` and the SSE stream were unauthenticated | Anyone on the network could read your full net worth, positions and journal | Deny-by-default; owner-scoped reads |
| 2 | Writes were open whenever `API_TOKEN` was unset | Unauthenticated trading | Writes always need a session or a key |
| 3 | A single shared bearer token, compared with `!==` (not constant-time), stored in `localStorage` | Token theft via XSS; timing leaks; no revocation | Hashed per-agent keys with constant-time compare; browser uses an HttpOnly cookie, never a JS-readable token |
| 4 | `x-actor` header set by the caller | Forged audit trail | Actor derived from the authenticated identity |
| 5 | `POST /api/settings` accepted any key/value | Mass assignment of arbitrary settings | Typed requests; unknown fields → 400 |
| 6 | Floats and no transactions | Rounding drift; half-applied trades | `decimal`; one atomic commit per command; optimistic concurrency |
| 7 | UI built with `innerHTML` string templates | XSS if any field held markup | React escaping + strict CSP (`script-src 'self'`) |
| 8 | Container ran as root with source mounted read-write | Container escape blast radius | Chiseled non-root image, read-only root FS, `cap_drop: ALL` |

## Controls

| OWASP | Control | Test |
|---|---|---|
| A01 Access control | Fallback policy requires auth; owner id only from the principal; every query keyed by owner | `Anonymous_reads_are_rejected`, `Each_user_sees_only_their_own_portfolio`, `One_owner_never_sees_anothers_inbox` |
| A01 CSRF | SameSite=Strict cookie + required `X-Finance-Client` header + Origin check for cookie writes; key requests exempt (no ambient credentials) | `Csrf_header_is_required_for_cookie_writes`, `Cross_origin_cookie_write_is_rejected` |
| A01 Least privilege | Read-only keys can't write; no key can manage keys, change the name or password, or see the inbox link | `Read_only_key_can_read_but_not_write`, `Keys_cannot_create_or_list_keys`, `An_api_key_cannot_take_the_account_over`, `The_inbox_screen_is_for_the_signed_in_browser_only` |
| A01 SSRF | Users can't supply an address to fetch. Every outbound host is fixed in code (list below), and each connection is refused if the name leads to a private, loopback, Tailscale or metadata address, redirects included | `PublicNetworkTests` |
| A02 Misconfiguration | CSP, nosniff, DENY framing, no-referrer, Permissions-Policy, COOP/CORP, no `Server` header, `no-store` on API, `AllowedHosts` | `Security_headers_are_set_and_server_is_hidden`, `Api_responses_are_never_cached` |
| A03 Supply chain | npm lockfile and exact NuGet versions; NuGet audit fails the build on known CVEs; `npm audit`; React is the only runtime frontend dependency; no third-party scripts; base images pulled fresh on every deploy | build |
| A04 Cryptography | PBKDF2 passwords; SHA-256 key hashes, shown once; the Google client secret, Google token and statement passwords sealed with AES-256 + HMAC, bound to their owner and purpose; HSTS; `__Host-` cookies | `Key_secret_is_returned_once_and_never_listed`, `Saved_secrets_are_never_sent_back_and_never_readable_in_the_database` |
| A05 Injection and XSS | EF Core parameters; allow-listed enums; ticker regex; React escaping; CSP without inline script or style; news reduced to plain text with https links only, document type declarations refused | `Invalid_trades_return_field_errors`, `Invalid_tickers_are_rejected`, `News_becomes_plain_text_with_safe_links_only`, `News_refuses_document_type_declarations` |
| API3 Mass assignment | `UnmappedMemberHandling.Disallow` | `Unknown_json_fields_are_rejected` |
| A06 Insecure design | Bounded inputs (`Rules.cs`); 2 MB body cap; JSON depth 32; rate limits (auth 10/min/IP, global token bucket); SSE stream cap; manual refresh once a minute | `Manual_refresh_is_limited_to_once_a_minute`, domain tests |
| A06 Uploads and attachments | Statements: 10 MB cap, type sniffed from the bytes, 2 parses at once, 20 s timeout, page and line caps; account numbers read from a file reduced to the last 4 digits. A whole number is kept only when the owner types it in: sealed with Data Protection, sent back only to a signed-in browser, never to an API key | `Oversized_uploads_are_rejected`, `Wrong_files_and_wrong_accounts_are_refused_with_field_errors`, `Read_only_keys_cannot_import`, `An_account_number_is_sealed_and_only_a_browser_reads_it_back` |
| A07 Authentication | 12+ character passphrases; lockout 5 tries / 15 min, also on the change-password form; identical errors and timing for unknown accounts; changing the password signs other devices out within 5 min | `Login_errors_do_not_reveal_whether_the_account_exists`, `Changing_the_password_needs_the_old_one_and_ends_the_old_one` |
| A08 Integrity of bank email | An email counts only when Google's own verdict (the topmost `Authentication-Results`) says the bank's domain signed it and the sender address matches exactly. A statement that doesn't add up isn't filed unattended | `Only_mail_google_ties_to_the_bank_counts`, `Forged_and_foreign_alerts_change_nothing`, `A_narration_cannot_pose_as_another_field`, `A_statement_that_does_not_add_up_is_not_filed_unattended` |
| A09 Logging | Structured auth logs (user id, IP), never passwords, tokens or email contents; every money movement in an append-only ledger with its actor | ledger tests |
| A10 Exceptional conditions | ProblemDetails without stacks; writes are one transaction or nothing; a feed in an unexpected shape is a failed refresh, never a wrong price, and the last good prices stay with their date | `Malformed_json_is_a_400_not_a_500`, `An_empty_ngx_list_is_a_failed_refresh`, `A_dead_feed_keeps_the_last_prices_and_says_so` |

## Bank email

- One Google permission, `gmail.readonly`. The app can't send, change or delete mail. Google has no narrower permission that allows reading a message body, so the limit to bank senders is enforced here: only messages from the fixed bank addresses are ever opened.
- The sign-in uses PKCE and a single-use state tied to the browser that started it (`Googles_answer_works_once_and_only_in_the_browser_that_asked`).
- Disconnecting deletes the token here and revokes it at Google.
- A statement password typed during an upload is used in memory only. One saved under Settings > Email is sealed so statements can be opened unattended, and can be replaced or forgotten there.
- **What sealing doesn't cover:** the keys live in `App_Data/keys`, beside the database. The daily database copies are useless without them, but someone who copies all of `App_Data` can open the secrets. Keep that folder private to the service's user.

## Outbound connections

| Host | For | What it learns |
|---|---|---|
| `doclib.ngxgroup.com` | NGX prices and index | Nothing personal: the whole list is fetched |
| `quote.cnbc.com` | US prices | Which US symbols are followed |
| `open.er-api.com` | Dollar rate | Nothing personal |
| Nairametrics, BusinessDay, TechCabal, CNBC and MarketWatch feeds | News | Nothing personal |
| `news.google.com` | Headlines about followed companies and topics | Those company names and topics |
| `accounts.google.com` (in the browser), `oauth2.googleapis.com`, `gmail.googleapis.com` | Bank email, only once connected | The connected account |

Set `Market__Enabled=false` or `Mail__Enabled=false` to switch either group off.

## Production checklist

- [ ] Run behind TLS (Caddy, nginx, Cloudflare Tunnel or Tailscale Funnel) and set `ForwardedHeaders__Enabled=true` **only** in that case. The app then trusts the address its proxy reports, so its port must stay bound to `127.0.0.1` (as in `docker-compose.yml`); otherwise anyone could fake an address and dodge the sign-in limit.
- [ ] Set `AllowedHosts` to your hostname. It also decides which addresses can appear in the Google sign-in link.
- [ ] Set `Auth__AllowRegistration=false` once your account exists.
- [ ] Back up the `App_Data` volume (SQLite database and `keys/`). Losing `keys/` signs everyone out; leaking it lets someone forge sessions and, with the database, open saved secrets. The app keeps verified daily copies in `App_Data/backups`; copy them off the server as well.
- [ ] Keep statement files out of the repository: `.gitignore` and `.dockerignore` exclude `*.pdf`, `*.csv` and `*.db`.
- [ ] Prefer read-only keys for agents; revoke unused keys.
