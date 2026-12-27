using Npgsql;
using VyshMarket.Api;
using VyshMarket.Contracts;
using VyshMarket.Database;
using VyshMarket.Messaging;
using VyshMarket.PaymentsService;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddServiceApi();
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddMessaging<PaymentRequested, PaymentRequestedHandler>(Routes.Requested);

builder.Services.AddScoped<IAccountRepository, AccountRepository>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddHostedService<InboxProcessor>();

var app = builder.Build();
await app.Services.GetRequiredService<NpgsqlDataSource>().InitializeAsync(typeof(Program).Assembly);
app.UseServiceApi();
app.MapAccountEndpoints();
await app.RunAsync();
