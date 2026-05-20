using System.Collections.Generic;

namespace Argos.Domain.Events;

/// <summary>
/// Pure transformation that takes a raw event payload + caller-supplied
/// metadata and returns a metadata dictionary with every backend-required
/// key filled in (env_id, client_ip, externalID, …).
/// </summary>
public static class EventNormalizer
{
    public static Dictionary<string, string> Normalize(
        Dictionary<string, object> payload,
        Dictionary<string, string>? metadata,
        string environmentId)
    {
        var m = metadata != null
            ? new Dictionary<string, string>(metadata)
            : new Dictionary<string, string>();

        if (!m.ContainsKey("env_id") && !string.IsNullOrEmpty(environmentId))
            m["env_id"] = environmentId;

        if (!m.ContainsKey("client_ip"))
            FillClientIp(m, payload);

        if (!m.ContainsKey("externalID") && !m.ContainsKey("external_id"))
            FillUserId(m, payload);

        return m;
    }

    private static void FillClientIp(Dictionary<string, string> m, Dictionary<string, object> payload)
    {
        if (m.TryGetValue("ipAddress", out var ipAddr))
        {
            m["client_ip"] = ipAddr;
            return;
        }
        if (payload.TryGetValue("ip_address", out var pIp) && pIp is string pIpStr)
        {
            m["client_ip"] = pIpStr;
            return;
        }
        if (payload.TryGetValue("actor", out var pActor) &&
            pActor is Dictionary<string, object> actor &&
            actor.TryGetValue("ip", out var aIp) &&
            aIp is string aIpStr)
        {
            m["client_ip"] = aIpStr;
        }
    }

    private static void FillUserId(Dictionary<string, string> m, Dictionary<string, object> payload)
    {
        var userId = "anonymous";
        if (payload.TryGetValue("user_id", out var pUid) && pUid is string pUidStr)
            userId = pUidStr;
        else if (payload.TryGetValue("actor", out var pActor) &&
                 pActor is Dictionary<string, object> actor &&
                 actor.TryGetValue("user_id", out var aUid) &&
                 aUid is string aUidStr)
            userId = aUidStr;

        m["externalID"] = userId;
    }
}
