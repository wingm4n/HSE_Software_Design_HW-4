namespace VyshMarket.PaymentsService;

public interface IPaymentService
{
    Task<bool> ProcessNextAsync(CancellationToken ct);
}
