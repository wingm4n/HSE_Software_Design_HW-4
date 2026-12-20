using Npgsql;
using VyshMarket.Api;
using VyshMarket.Contracts;
using VyshMarket.Database;
using VyshMarket.Messaging;
using VyshMarket.OrdersService;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddServiceApi();
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddMessaging<PaymentCompleted, PaymentCompletedHandler>(Routes.Completed);

builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<IOrderService, OrderService>();

var app = builder.Build();
await app.Services.GetRequiredService<NpgsqlDataSource>().InitializeAsync(typeof(Program).Assembly);
app.UseServiceApi();
app.MapOrderEndpoints();
await app.RunAsync();
