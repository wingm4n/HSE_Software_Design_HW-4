using Moq;
using VyshMarket.Contracts;
using VyshMarket.Messaging;
using VyshMarket.OrdersService;
using VyshMarket.PaymentsService;

namespace VyshMarket.UnitTests;

public sealed class ServiceTests
{
    private readonly Mock<IOrderRepository> _orders = new(MockBehavior.Strict);
    private readonly Mock<IAccountRepository> _accounts = new(MockBehavior.Strict);
    private readonly Guid _user = Guid.NewGuid();

    [Fact]
    public async Task OrderAndPaymentRequestDescribeTheSamePurchase()
    {
        _orders.Setup(x => x.CreateAsync(It.IsAny<OrderDto>(), It.IsAny<PaymentRequested>(), "key", default))
            .ReturnsAsync((OrderDto order, PaymentRequested message, string? _, CancellationToken _) =>
            {
                Assert.Equal("NEW", order.Status);
                Assert.Equal(order.Id, message.OrderId);
                Assert.Equal(_user, message.UserId);
                Assert.Equal(42.15m, message.Amount);
                Assert.NotEqual(Guid.Empty, message.MessageId);
                return (order, true);
            });

        var result = await new OrderService(_orders.Object, TimeProvider.System)
            .CreateAsync(_user, new(42.15m, "Кружка"), "key", default);

        Assert.Equal(Creation.Created, result.Result);
        _orders.VerifyAll();
    }

    [Theory]
    [InlineData(50, "Кружка", Creation.Replayed)]
    [InlineData(51, "Кружка", Creation.Conflict)]
    [InlineData(50, "Худи", Creation.Conflict)]
    public async Task ReusingAnOrderKeyRequiresMatchingData(int amount, string description, Creation expected)
    {
        var existing = new OrderDto(Guid.NewGuid(), _user, 50, "Кружка", "FINISHED");
        _orders.Setup(x => x.CreateAsync(It.IsAny<OrderDto>(), It.IsAny<PaymentRequested>(), "key", default))
            .ReturnsAsync((existing, false));
        var service = new OrderService(_orders.Object, TimeProvider.System);

        var result = await service.CreateAsync(_user, new(amount, description), "key", default);

        Assert.Equal(expected, result.Result);
        Assert.Equal(expected == Creation.Replayed ? existing : null, result.Order);
        _orders.VerifyAll();
    }

    [Theory]
    [InlineData(0, "Item", Creation.InvalidAmount)]
    [InlineData(-1, "Item", Creation.InvalidAmount)]
    [InlineData(0.001, "Item", Creation.InvalidAmount)]
    [InlineData(10, " ", Creation.InvalidDescription)]
    [InlineData(10, null, Creation.InvalidDescription)]
    public async Task InvalidOrderNeverReachesStorage(double amount, string? description, Creation expected)
    {
        var result = await new OrderService(_orders.Object, TimeProvider.System)
            .CreateAsync(_user, new((decimal)amount, description!), null, default);
        Assert.Equal(expected, result.Result);
        _orders.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DepositWithFractionalKopecksIsRejected()
    {
        var result = await new AccountService(_accounts.Object).DepositAsync(_user, 1.001m, null, default);
        Assert.Equal(DepositOutcome.Invalid, result.Outcome);
        _accounts.VerifyNoOtherCalls();
    }

    [Fact]
    public void MoneyFitsTheDatabaseColumn()
    {
        Assert.True(Money.IsValid(Money.Maximum));
        Assert.False(Money.IsValid(Money.Maximum + 0.01m));
        Assert.True(Money.IsValid(0.01m));
    }

    [Fact]
    public async Task ZeroBalanceIsDifferentFromMissingAccount()
    {
        _accounts.SetupSequence(x => x.GetBalanceAsync(_user, default)).ReturnsAsync((decimal?)null).ReturnsAsync(0m);
        var service = new AccountService(_accounts.Object);
        Assert.Null(await service.FindAsync(_user, default));
        Assert.Equal(new AccountDto(_user, 0), await service.FindAsync(_user, default));
    }

    [Theory]
    [InlineData(PaymentResult.Succeeded, "FINISHED")]
    [InlineData(PaymentResult.AccountNotFound, "CANCELLED")]
    [InlineData(PaymentResult.InsufficientFunds, "CANCELLED")]
    public async Task PaymentOutcomeDefinesOrderStatus(PaymentResult result, string status)
    {
        Guid id = Guid.NewGuid();
        _orders.Setup(x => x.CompleteAsync(id, status, default)).ReturnsAsync(true);
        var handler = new PaymentCompletedHandler(_orders.Object);
        Assert.True(await handler.HandleAsync(new(Guid.NewGuid(), id, result, DateTimeOffset.UtcNow), default));
        _orders.VerifyAll();
    }

    [Fact]
    public async Task UnknownPaymentOutcomeCannotCancelOrder()
    {
        var handler = new PaymentCompletedHandler(_orders.Object);
        Assert.False(await handler.HandleAsync(new(Guid.NewGuid(), Guid.NewGuid(), (PaymentResult)45,
            DateTimeOffset.UtcNow), default));
        _orders.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MalformedPaymentCannotEnterInbox()
    {
        var repository = new Mock<IPaymentRepository>(MockBehavior.Strict);
        var handler = new PaymentRequestedHandler(repository.Object);
        Assert.False(await handler.HandleAsync(new(Guid.Empty, Guid.NewGuid(), _user, 5, DateTimeOffset.UtcNow), default));
        repository.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 8)]
    [InlineData(6, 30)]
    [InlineData(1000, 30)]
    public void RetryDelayIsBounded(int attempt, int expected) =>
        Assert.Equal(expected, RetryPolicy.Seconds(attempt));
}
