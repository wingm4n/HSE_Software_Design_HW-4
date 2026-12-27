using Moq;
using VyshMarket.Contracts;
using VyshMarket.PaymentsService;

namespace VyshMarket.UnitTests;

public sealed class PaymentServiceTests
{
    [Theory]
    [InlineData(true, true, PaymentResult.Succeeded)]
    [InlineData(true, false, PaymentResult.InsufficientFunds)]
    [InlineData(false, false, PaymentResult.AccountNotFound)]
    public async Task EachDebitOutcomeProducesTheCorrespondingMessage(
        bool exists, bool debited, PaymentResult expected)
    {
        var attempt = new DebitAttempt(Guid.NewGuid(), exists, debited);
        var payments = new Mock<IPaymentRepository>(MockBehavior.Strict);
        var clock = new Mock<TimeProvider>(MockBehavior.Strict);
        var now = DateTimeOffset.UtcNow;
        clock.Setup(x => x.GetUtcNow()).Returns(now);
        payments.Setup(x => x.ProcessNextAsync(It.IsAny<Func<DebitAttempt, PaymentCompleted>>(), default))
            .ReturnsAsync((Func<DebitAttempt, PaymentCompleted> createResult, CancellationToken _) =>
            {
                var message = createResult(attempt);
                Assert.Equal(expected, message.Result);
                Assert.Equal(attempt.OrderId, message.OrderId);
                Assert.Equal(now, message.CreatedAt);
                Assert.NotEqual(Guid.Empty, message.MessageId);
                return true;
            });

        var service = new PaymentService(payments.Object, clock.Object);

        Assert.True(await service.ProcessNextAsync(default));
        payments.VerifyAll();
        clock.VerifyAll();
    }

    [Fact]
    public async Task ConflictingDuplicateIsRejectedByTheHandler()
    {
        var payments = new Mock<IPaymentRepository>(MockBehavior.Strict);
        var request = new PaymentRequested(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 25, DateTimeOffset.UtcNow);
        payments.Setup(x => x.ReceiveAsync(request, default)).ReturnsAsync(false);

        var handler = new PaymentRequestedHandler(payments.Object);

        Assert.False(await handler.HandleAsync(request, default));
        payments.VerifyAll();
    }
}
