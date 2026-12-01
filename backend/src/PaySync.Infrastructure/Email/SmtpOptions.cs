using System.ComponentModel.DataAnnotations;
using MimeKit;

namespace PaySync.Infrastructure.Email;

internal sealed class SmtpOptions : IValidatableObject
{
    [Required]
    public string Host { get; set; } = "";

    [Range(1, 65535)]
    public int Port { get; set; } = 25;

    [Required]
    public string From { get; set; } = "";

    /// <summary>For one email, from connecting to the end.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!MailboxAddress.TryParse(From, out _))
        {
            yield return new ValidationResult("Smtp:From must be an email address.", [nameof(From)]);
        }
    }
}
