using FinanceOs.Application.Notices;
using FinanceOs.Domain.Portfolios;
using Microsoft.EntityFrameworkCore;

namespace FinanceOs.Infrastructure.Persistence;

internal sealed class NoticeStore(FinanceDbContext db) : INoticeStore
{
    public async Task<IReadOnlyList<NoticeMark>> GetAsync(Guid portfolioId, CancellationToken ct) =>
        await db.NoticeMarks.Where(m => m.PortfolioId == portfolioId).ToListAsync(ct);

    public void Add(NoticeMark mark) => db.NoticeMarks.Add(mark);
    public void RemoveRange(IEnumerable<NoticeMark> marks) => db.NoticeMarks.RemoveRange(marks);
}
