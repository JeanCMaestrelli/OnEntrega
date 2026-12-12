namespace OnEntrega.Contracts.V1;

public sealed record FinanceSummary(decimal Sales, int Orders, decimal Received, decimal OpeningReceivable, decimal Receivable, int PendingOrders);
public sealed record FinanceDay(DateOnly Date, decimal Sales, decimal Received);
public sealed record FinanceMethod(string Method, decimal Amount);
public sealed record FinanceEntry(Guid Id, Guid OrderId, long OrderNumber, string CustomerName, string UnitName,
    DateTimeOffset? OccurredAt, decimal Amount, decimal? Received, decimal? Pending, string? Method, string? Source);
public sealed record FinanceResponse(DateTimeOffset GeneratedAt, DateOnly From, DateOnly To, string TimeZone,
    OverviewUnitResponse[] Units, FinanceSummary Summary, FinanceDay[] Days, FinanceMethod[] Methods,
    string View, FinanceEntry[] Items, int Total, int Page, int PageSize);
