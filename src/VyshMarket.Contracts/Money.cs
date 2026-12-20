namespace VyshMarket.Contracts;

public static class Money
{
    public const decimal Maximum = 9999999999999999.99m;

    public static bool IsValid(decimal amount) =>
        amount is > 0 and <= Maximum && decimal.Round(amount, 2) == amount;
}
