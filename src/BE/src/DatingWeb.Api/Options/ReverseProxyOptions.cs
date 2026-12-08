using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace DatingWeb.Api.Options;

public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    public bool Enabled { get; set; } = true;
    public int ForwardLimit { get; set; } = 1;
    public string[] KnownProxies { get; set; } = [];
    public string[] KnownNetworks { get; set; } = [];

    public static bool TryParseCidrNetwork(string? rawCidr, out IPAddress prefixAddress, out int prefixLength)
    {
        prefixAddress = IPAddress.None;
        prefixLength = 0;

        if (string.IsNullOrWhiteSpace(rawCidr))
        {
            return false;
        }

        var parts = rawCidr.Trim().Split('/', StringSplitOptions.None);
        if (parts.Length != 2)
        {
            return false;
        }

        if (!IPAddress.TryParse(parts[0].Trim(), out var parsedIp))
        {
            return false;
        }

        if (!int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLength))
        {
            return false;
        }

        var maxBits = parsedIp.AddressFamily switch
        {
            AddressFamily.InterNetwork => 32,
            AddressFamily.InterNetworkV6 => 128,
            _ => -1
        };

        if (maxBits < 0 || parsedLength < 0 || parsedLength > maxBits)
        {
            return false;
        }

        prefixAddress = parsedIp;
        prefixLength = parsedLength;
        return true;
    }
}

public sealed class ReverseProxyOptionsValidator : IValidateOptions<ReverseProxyOptions>
{
    public ValidateOptionsResult Validate(string? name, ReverseProxyOptions options)
    {
        var failures = new List<string>();

        if (options.ForwardLimit <= 0)
        {
            failures.Add("ReverseProxy:ForwardLimit must be at least 1.");
        }

        if (options.KnownProxies is null)
        {
            failures.Add("ReverseProxy:KnownProxies must not be null.");
        }
        else
        {
            for (var i = 0; i < options.KnownProxies.Length; i++)
            {
                var rawProxy = options.KnownProxies[i];
                if (string.IsNullOrWhiteSpace(rawProxy) || !IPAddress.TryParse(rawProxy.Trim(), out _))
                {
                    failures.Add($"ReverseProxy:KnownProxies[{i}] ('{rawProxy}') is not a valid IP address.");
                }
            }
        }

        if (options.KnownNetworks is null)
        {
            failures.Add("ReverseProxy:KnownNetworks must not be null.");
        }
        else
        {
            for (var i = 0; i < options.KnownNetworks.Length; i++)
            {
                var rawNetwork = options.KnownNetworks[i];
                if (!ReverseProxyOptions.TryParseCidrNetwork(rawNetwork, out _, out _))
                {
                    failures.Add($"ReverseProxy:KnownNetworks[{i}] ('{rawNetwork}') is not a valid CIDR network (e.g. 172.16.0.0/12).");
                }
            }
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
