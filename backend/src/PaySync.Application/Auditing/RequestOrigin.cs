using System.Net;

namespace PaySync.Application.Auditing;

/// <summary>Where a change came from, as written to the audit log.</summary>
public sealed record RequestOrigin(string TraceId, IPAddress? ClientIp);
