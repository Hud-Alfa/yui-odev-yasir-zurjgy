using System.Globalization;
using PaySync.Application.Payments;

namespace PaySync.Infrastructure.Payments;

internal static class AccountMask
{
    public static string MaskName(string firstName, string lastName) => $"{Mask(firstName)} {Mask(lastName)}";

    // Adminin müşterisi yoktur, ona her hesap maskelidir.
    public static TransactionAccount View(
        string accountNumber, Guid? ownerId, Guid? viewerCustomerId, string? maskedName) =>
        ownerId is not null && ownerId == viewerCustomerId
            ? new TransactionAccount(accountNumber)
            : new TransactionAccount($"********{accountNumber[^4..]}", maskedName);

    private static string Mask(string name) => $"{StringInfo.GetNextTextElement(name)}***";
}
