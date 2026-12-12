using System;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using LabGame.Net;

namespace LabGame.Relay;

/// <summary>Builds the relay's web app: the WebSocket endpoint at <see cref="RelayProtocol.Path"/>, /health and /.</summary>
public static class RelayApp
{
  /// <param name="options">Limits.</param>
  /// <param name="endpoint">Where to listen (IPv6Any: every interface); port 0 picks a free one (read it back from <c>app.Urls</c> after starting).</param>
  /// <param name="minimumLogLevel">Information logs rooms opening and closing and every refused join.</param>
  public static WebApplication Build(RelayOptions options, IPEndPoint endpoint, LogLevel minimumLogLevel = LogLevel.Information)
  {
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions());
    builder.Logging.ClearProviders();
    builder.Logging.AddSimpleConsole(console =>
    {
      console.SingleLine = true;
      console.TimestampFormat = "HH:mm:ss ";
    });
    builder.Logging.SetMinimumLevel(minimumLogLevel);
    builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
    builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", minimumLogLevel);

    builder.WebHost.UseShutdownTimeout(TimeSpan.FromSeconds(5));
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
      kestrel.AddServerHeader = false;
      // ListenAnyIP binds IPv6 dual-stack and falls back to IPv4 where IPv6 is off.
      if (endpoint.Address.Equals(IPAddress.IPv6Any)) kestrel.ListenAnyIP(endpoint.Port);
      else kestrel.Listen(endpoint);
      // Hard ceilings behind the relay's own MaxConnections, which closes newcomers with a reason.
      kestrel.Limits.MaxConcurrentConnections = options.MaxConnections + 100;
      kestrel.Limits.MaxConcurrentUpgradedConnections = options.MaxConnections + 50;
      kestrel.Limits.MaxRequestBodySize = 1024;
      kestrel.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
      kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
      kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
    });
    builder.Services.AddSingleton(options);
    builder.Services.AddSingleton<RelayServer>();

    var app = builder.Build();
    var relay = app.Services.GetRequiredService<RelayServer>();
    app.Lifetime.ApplicationStopping.Register(relay.Shutdown);

    // KeepAlive* here are only defaults; RelayServer passes its own on accept.
    app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = options.KeepAliveInterval });
    app.Map(RelayProtocol.Path, relay.AcceptAsync);
    app.MapGet("/health", context =>
    {
      context.Response.ContentType = "text/plain";
      return context.Response.WriteAsync(relay.HealthText());
    });
    app.MapGet("/", context =>
    {
      context.Response.ContentType = "text/plain";
      return context.Response.WriteAsync($"LabGame relay, protocol {RelayProtocol.Version}. WebSocket: {RelayProtocol.Path}  Health: /health\n");
    });
    return app;
  }
}
