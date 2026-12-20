using System.ComponentModel.DataAnnotations;

namespace VyshMarket.Messaging;

public sealed class RabbitOptions
{
    [Required] public string HostName { get; init; } = "localhost";
    [Required] public string UserName { get; init; } = "guest";
    [Required] public string Password { get; init; } = "guest";
    [Range(10, 5000)] public int PollMilliseconds { get; init; } = 150;
}
