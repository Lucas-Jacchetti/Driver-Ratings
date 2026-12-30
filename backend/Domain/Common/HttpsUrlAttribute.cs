using System.ComponentModel.DataAnnotations;

namespace backend.Domain.Common;

/// <summary>
/// Aceita null ou uma URL absoluta https de até 2048 caracteres.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter | AttributeTargets.Field)]
public sealed class HttpsUrlAttribute : ValidationAttribute
{
    public const int MaxUrlLength = 2048;

    public HttpsUrlAttribute() : base("The image URL must be a valid https:// address.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is null)
        {
            return true;
        }

        return value is string url
            && url.Length <= MaxUrlLength
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo);
    }
}
