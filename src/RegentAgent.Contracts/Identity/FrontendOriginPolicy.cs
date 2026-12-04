namespace RegentAgent.Contracts.Identity;

public static class FrontendOriginPolicy
{
    public static void ValidateExactOrigins(IReadOnlyList<string> origins, bool requireHttps,
        string configurationName, params string[] prohibitedOrigins)
    {
        if (origins.Distinct(StringComparer.Ordinal).Count() != origins.Count)
            throw new InvalidOperationException($"{configurationName} must not contain duplicates.");

        foreach (var origin in origins)
        {
            if (string.IsNullOrWhiteSpace(origin) || origin.Contains('*')
                || prohibitedOrigins.Any(prohibited => origin.Equals(prohibited, StringComparison.OrdinalIgnoreCase))
                || !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || uri.AbsolutePath != "/"
                || !string.Equals(uri.GetLeftPart(UriPartial.Authority), origin, StringComparison.Ordinal)
                || (requireHttps && uri.Scheme != Uri.UriSchemeHttps))
                throw new InvalidOperationException(
                    $"{configurationName} must contain exact HTTP(S) origins without paths, wildcards, user info, query, fragment, trailing slash, or the other application's origin; Production requires HTTPS.");
        }
    }
}
