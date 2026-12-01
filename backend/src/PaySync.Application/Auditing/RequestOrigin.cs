using System.Net;

namespace PaySync.Application.Auditing;

public sealed record RequestOrigin(string TraceId, IPAddress? ClientIp);
