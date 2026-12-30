using System.Globalization;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;
using FinanceOs.Infrastructure.ApiKeys;
using FinanceOs.Infrastructure.Identity;
using FinanceOs.Infrastructure.Markets;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FinanceOs.Infrastructure.Persistence;

public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Portfolio> Portfolios => Set<Portfolio>();
    public DbSet<LedgerEntry> Ledger => Set<LedgerEntry>();
    public DbSet<ActivityEvent> Activity => Set<ActivityEvent>();
    public DbSet<JournalNote> Notes => Set<JournalNote>();
    public DbSet<FxQuote> FxQuotes => Set<FxQuote>();
    public DbSet<NetWorthSnapshot> Snapshots => Set<NetWorthSnapshot>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<Repayment> Repayments => Set<Repayment>();
    public DbSet<StatementImport> StatementImports => Set<StatementImport>();
    public DbSet<CategoryRule> CategoryRules => Set<CategoryRule>();

    public DbSet<NoticeMark> NoticeMarks => Set<NoticeMark>();

    public DbSet<MailLink> MailLinks => Set<MailLink>();
    public DbSet<MailMessage> MailMessages => Set<MailMessage>();

    public DbSet<MarketCacheEntry> MarketCache => Set<MarketCacheEntry>();
    public DbSet<DailyClose> DailyCloses => Set<DailyClose>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var b = builder;
        b.Entity<AppUser>(u => u.Property(x => x.DisplayName).HasMaxLength(60));

        b.Entity<Portfolio>(p =>
        {
            p.ToTable("Portfolios");
            p.HasKey(x => x.Id);
            p.Property(x => x.OwnerId).IsRequired().HasMaxLength(450);
            p.HasIndex(x => x.OwnerId).IsUnique();
            p.HasOne<AppUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);

            // Optimistic concurrency: UPDATE … WHERE Version = @original. A racing write affects 0 rows and fails.
            p.Property(x => x.Version).IsConcurrencyToken();

            p.OwnsMany(x => x.Holdings, h =>
            {
                h.ToTable("Holdings");
                h.WithOwner().HasForeignKey("PortfolioId");
                h.HasKey("PortfolioId", nameof(Holding.Ticker));
                h.Property(x => x.Ticker).HasMaxLength(15);
                h.Property(x => x.Name).IsRequired().HasMaxLength(Rules.NameMax);
                h.Property(x => x.Strategy).IsRequired().HasMaxLength(Rules.StrategyMax);
                h.Ignore(x => x.Currency);
                h.Ignore(x => x.MarketValue);
                h.Ignore(x => x.CostBasis);
            });
            p.Navigation(x => x.Holdings).UsePropertyAccessMode(PropertyAccessMode.Field);

            p.OwnsMany(x => x.Budget, l =>
            {
                l.ToTable("BudgetLines");
                l.WithOwner().HasForeignKey("PortfolioId");
                l.HasKey(x => x.Id);
                l.Property(x => x.Id).ValueGeneratedNever(); // client-set keys must INSERT, not UPDATE
                l.Property(x => x.Item).IsRequired().HasMaxLength(Rules.NameMax);
                l.Property(x => x.Notes).IsRequired().HasMaxLength(Rules.StrategyMax);
            });
            p.Navigation(x => x.Budget).UsePropertyAccessMode(PropertyAccessMode.Field);

            p.OwnsMany(x => x.Watchlist, w =>
            {
                w.ToTable("Watchlist");
                w.WithOwner().HasForeignKey("PortfolioId");
                w.HasKey("PortfolioId", nameof(WatchItem.Ticker));
                w.Property(x => x.Ticker).HasMaxLength(15);
                w.Property(x => x.Name).IsRequired().HasMaxLength(Rules.NameMax);
                w.Property(x => x.Thesis).IsRequired().HasMaxLength(Rules.JournalMax);
                w.Property(x => x.Series)
                    .HasConversion(
                        v => string.Join(';', v.Select(d => d.ToString(CultureInfo.InvariantCulture))),
                        s => s.Length == 0 ? new List<decimal>() : s.Split(';', StringSplitOptions.None).Select(x => decimal.Parse(x, CultureInfo.InvariantCulture)).ToList(),
                        new ValueComparer<List<decimal>>((a, c) => a!.SequenceEqual(c!), v => v.Aggregate(0, (h, d) => HashCode.Combine(h, d)), v => v.ToList()));
            });
            p.Navigation(x => x.Watchlist).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        b.Entity<LedgerEntry>(e =>
        {
            e.ToTable("Ledger");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PortfolioId);
            e.Property(x => x.Ticker).HasMaxLength(15);
            e.Property(x => x.Note).IsRequired().HasMaxLength(Rules.NoteMax);
            e.Property(x => x.Actor).IsRequired().HasMaxLength(64);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ActivityEvent>(e =>
        {
            e.ToTable("Activity");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PortfolioId);
            e.Property(x => x.Actor).IsRequired().HasMaxLength(64);
            e.Property(x => x.Summary).IsRequired().HasMaxLength(300);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<JournalNote>(e =>
        {
            e.ToTable("Notes");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PortfolioId);
            e.Property(x => x.Author).IsRequired().HasMaxLength(64);
            e.Property(x => x.Text).IsRequired().HasMaxLength(Rules.JournalMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FxQuote>(e =>
        {
            e.ToTable("FxQuotes");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.PortfolioId);
            e.Property(x => x.Source).IsRequired().HasMaxLength(Rules.SourceMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<NetWorthSnapshot>(e =>
        {
            e.ToTable("NetWorthSnapshots");
            e.HasKey(x => new { x.PortfolioId, x.Month });
            e.Property(x => x.Month).HasMaxLength(7);
            e.Ignore(x => x.NetWorth);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<NoticeMark>(e =>
        {
            e.ToTable("NoticeMarks");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.PortfolioId, x.Key }).IsUnique();
            e.Property(x => x.Key).IsRequired().HasMaxLength(NoticeMark.KeyMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApiKey>(e =>
        {
            e.ToTable("ApiKeys");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Prefix);
            e.HasIndex(x => x.OwnerId);
            e.Property(x => x.Name).IsRequired().HasMaxLength(40);
            e.Property(x => x.Prefix).IsRequired().HasMaxLength(12);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
        // ---------------------------------------------------------------- banking
        b.Entity<Account>(e =>
        {
            e.ToTable("Accounts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.PortfolioId);
            e.Property(x => x.Name).IsRequired().HasMaxLength(Account.NameMax);
            e.Property(x => x.Institution).IsRequired().HasMaxLength(Account.NameMax);
            e.Property(x => x.HolderName).IsRequired().HasMaxLength(Account.NameMax);
            e.Property(x => x.Mask).IsRequired().HasMaxLength(Account.MaskDigits);
            e.Property(x => x.SealedNumber).IsRequired().HasMaxLength(Account.SealedMax);
            e.Property(x => x.SealedChn).IsRequired().HasMaxLength(Account.SealedMax);
            e.Property(x => x.SealedDeposit).IsRequired().HasMaxLength(Account.SealedMax);
            e.Property(x => x.DepositBank).IsRequired().HasMaxLength(Account.NameMax);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BankTransaction>(e =>
        {
            e.ToTable("BankTransactions");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.AccountId, x.Fingerprint }).IsUnique(); // re-imports can never duplicate a line
            e.HasIndex(x => new { x.PortfolioId, x.PostedOn });
            e.HasIndex(x => new { x.PortfolioId, x.Counterparty });
            e.Property(x => x.Narration).IsRequired().HasMaxLength(BankTransaction.NarrationMax);
            e.Property(x => x.Counterparty).IsRequired().HasMaxLength(BankTransaction.CounterpartyMax);
            e.Property(x => x.Fingerprint).IsRequired().HasMaxLength(32);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Repayment>(e =>
        {
            e.ToTable("Repayments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.PortfolioId);
            e.HasIndex(x => x.TransactionId).IsUnique();
            e.Property(x => x.Person).IsRequired().HasMaxLength(Repayment.PersonMax);
            e.Property(x => x.What).IsRequired().HasMaxLength(Repayment.TextMax);
            e.Property(x => x.Note).IsRequired().HasMaxLength(Repayment.TextMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
            // Deleting an account takes its transactions with it, but not who still owes you.
            e.HasOne(x => x.Transaction).WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<StatementImport>(e =>
        {
            e.ToTable("StatementImports");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.PortfolioId);
            e.HasIndex(x => x.AccountId);
            e.Property(x => x.Source).IsRequired().HasMaxLength(40);
            e.Property(x => x.Issues).IsRequired().HasMaxLength(StatementImport.IssuesMax);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CategoryRule>(e =>
        {
            e.ToTable("CategoryRules");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.PortfolioId, x.Pattern }).IsUnique();
            e.Property(x => x.Pattern).IsRequired().HasMaxLength(CategoryRule.PatternMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---------------------------------------------------------------- bank email
        b.Entity<MailLink>(e =>
        {
            e.ToTable("MailLinks");
            e.HasKey(x => x.PortfolioId);
            e.Property(x => x.PortfolioId).ValueGeneratedNever();
            e.Property(x => x.OwnerId).IsRequired().HasMaxLength(450);
            e.Property(x => x.ClientId).IsRequired().HasMaxLength(200);
            e.Property(x => x.ClientSecret).IsRequired().HasMaxLength(MailLink.SealedMax);
            e.Property(x => x.RefreshToken).IsRequired().HasMaxLength(MailLink.SealedMax);
            e.Property(x => x.Address).IsRequired().HasMaxLength(254);
            e.Property(x => x.Problem).IsRequired().HasMaxLength(MailLink.ProblemMax);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<Portfolio>().WithOne().HasForeignKey<MailLink>(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
            e.OwnsMany(x => x.Banks, s =>
            {
                s.ToTable("MailBanks");
                s.WithOwner().HasForeignKey("PortfolioId");
                s.HasKey("PortfolioId", nameof(MailBankSetting.Bank));
                s.Property(x => x.Bank).ValueGeneratedNever();
                s.Property(x => x.StatementPassword).IsRequired().HasMaxLength(MailLink.SealedMax);
            });
            e.Navigation(x => x.Banks).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        b.Entity<MailMessage>(e =>
        {
            e.ToTable("MailMessages");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.PortfolioId, x.MessageId }).IsUnique(); // no email is ever filed twice
            e.Property(x => x.MessageId).IsRequired().HasMaxLength(64);
            e.Property(x => x.Detail).IsRequired().HasMaxLength(MailMessage.DetailMax);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---------------------------------------------------------------- market data (public, shared by all owners)
        b.Entity<MarketCacheEntry>(e =>
        {
            e.ToTable("MarketCache");
            e.HasKey(x => x.Feed);
            e.Property(x => x.Feed).ValueGeneratedNever();
            e.Property(x => x.Json).IsRequired();
        });

        b.Entity<DailyClose>(e =>
        {
            e.ToTable("DailyCloses");
            e.HasKey(x => new { x.Market, x.Symbol, x.Day });
            e.Property(x => x.Symbol).HasMaxLength(15);
        });
    }
}
