using System.Text.Json.Serialization;

namespace VyshMarket.Contracts;

public static class Routes
{
    public const string Requested = "payment.requested.v1";
    public const string Completed = "payment.completed.v1";
}

[JsonConverter(typeof(JsonStringEnumConverter<PaymentResult>))]
public enum PaymentResult { Succeeded = 1, InsufficientFunds, AccountNotFound }

public sealed record PaymentRequested(Guid MessageId, Guid OrderId, Guid UserId, decimal Amount,
    DateTimeOffset CreatedAt);

public sealed record PaymentCompleted(Guid MessageId, Guid OrderId, PaymentResult Result,
    DateTimeOffset CreatedAt);
