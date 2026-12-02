using System.Net;
using Eden.Infrastructure.Diagnostics;
using Eden.Infrastructure.Operations;
using Eden.Infrastructure.Registration;
using Eden.Protocol.Gateway;
using Eden.Server.Authentication;
using Eden.Server.Launcher;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IPAddress = System.Net.IPAddress;

namespace Eden.Server.Gateway;

internal static class LocalGateway
{
    public static WebApplication Create(
        GatewayRequests requests,
        LauncherOptions? configuration = null,
        IGatewayAuthentication? authentication = null,
        IPilotOperationScope? operations = null
    )
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var settings = configuration ?? new LauncherOptions();
        builder.WebHost.ConfigureKestrel(options =>
        {
            // The native client uses cleartext HTTP/2 to the launcher relay, which forwards the same headers over TLS.
            options.AllowAlternateSchemes = settings.CertificatePath is not null;
            options.Listen(
                IPAddress.Parse(settings.ListenAddress),
                settings.GatewayPort,
                endpoint =>
                {
                    endpoint.Protocols = HttpProtocols.Http2;
                    if (settings.CertificatePath is { } certificate)
                    {
                        endpoint.UseHttps(certificate, Environment.GetEnvironmentVariable("EDEN_CERTIFICATE_PASSWORD"));
                    }
                }
            );
        });
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(requests);
        if (operations is not null)
        {
            builder.Services.AddSingleton(operations);
        }
        builder.Services.AddSingleton(authentication ?? (IGatewayAuthentication)new PublicGatewayAuthentication());
        var app = builder.Build();
        app.Use(
            async (context, next) =>
            {
                // These duplex subscriptions cannot drain until their peer closes. Signal the real transport abort
                // when this gateway stops so gRPC readers wake without waiting for Kestrel's drain deadline.
                using var stopping = app.Lifetime.ApplicationStopping.Register(context.Abort);
                await next(context);
            }
        );
        if (settings.CertificatePath is not null)
        {
            app.Use(
                (context, next) =>
                {
                    if (context.Request.Scheme is not ("http" or "https"))
                    {
                        context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                        return Task.CompletedTask;
                    }
                    context.Request.Scheme = "https";
                    return next(context);
                }
            );
        }
        app.MapGrpcService<RequestStream>();
        app.MapGrpcService<NoticeStream>();
        app.MapGrpcService<EventStream>();
        return app;
    }

    private sealed class PublicGatewayAuthentication : IGatewayAuthentication
    {
        public long? Account(string authorization) => null;
    }
}

[Injectable]
internal sealed class RequestStream(
    GatewayRequests requests,
    IGatewayAuthentication authentication,
    IPilotOperationScope? operations = null
) : Requests.RequestsBase
{
    public override Task<Empty> Ping(Empty request, ServerCallContext context) => Task.FromResult(new Empty());

    public override async Task Send(IAsyncStreamReader<Request> input, IServerStreamWriter<Response> output, ServerCallContext context)
    {
        await context.WriteResponseHeadersAsync(new Metadata());
        await foreach (var request in input.ReadAllAsync(context.CancellationToken))
        {
            using var operation = operations?.Begin();
            string authorization = context.RequestHeaders.GetValue("authorization") ?? "";
            string? authenticationFailure = null;
            long? authenticatedAccount;
            if (authentication is DevelopmentIdentity identity)
            {
                authenticatedAccount = identity.Account(authorization, out authenticationFailure);
            }
            else
            {
                authenticatedAccount = authentication.Account(authorization);
            }

            long? account = authenticatedAccount;
            string type = Any.GetTypeName(request.Payload?.TypeUrl ?? "");
            var response = requests.Handle(request, account);
            if (
                response.StatusCode == (uint)HttpStatusCode.Unauthorized
                && (
                    type.StartsWith("eve_public.corporationgoal.api.", StringComparison.Ordinal)
                    || type.StartsWith("eve_public.goal.api.", StringComparison.Ordinal)
                )
            )
            {
                response.StatusMessage = account is null
                    ? authenticationFailure ?? "The bearer token was not recognized for an active account."
                    : "The request is missing its active character identity.";
            }
            bool unimplemented =
                response.StatusCode == (uint)HttpStatusCode.NotImplemented && GatewayRequests.IsKnownClientRequestType(type);
            string status = unimplemented ? $"{response.StatusCode}, known client request unimplemented" : $"{response.StatusCode}";
            ServerLog.Console.Debug($"Gateway {type} ({status}).");
            await output.WriteAsync(response);
        }
    }
}

[Injectable]
internal sealed class NoticeStream(GatewayRequests requests, IGatewayAuthentication authentication, IPilotOperationScope? operations = null)
    : Notices.NoticesBase
{
    public override Task<Empty> Ping(Empty request, ServerCallContext context) => Task.FromResult(new Empty());

    public override async Task Consume(IAsyncStreamReader<Empty> input, IServerStreamWriter<Notice> output, ServerCallContext context)
    {
        await context.WriteResponseHeadersAsync(new Metadata());
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(1));
        ShipSkinNoticeCursor skinNotices = new();
        PlexVaultNoticeCursor plexNotices = new();
        UserLicenseNoticeCursor licenseNotices = new();
        string authorization = context.RequestHeaders.GetValue("authorization") ?? "";
        async Task Receive()
        {
            while (await input.MoveNext(stopping.Token)) { }
        }
        async Task Publish()
        {
            long? subscribedAccount = null;
            IDisposable? noticeSubscription = null;
            void UpdateNoticeSubscription(long? accountId)
            {
                if (subscribedAccount == accountId)
                {
                    return;
                }
                noticeSubscription?.Dispose();
                noticeSubscription = accountId is long account ? requests.RegisterNoticeStream(account) : null;
                subscribedAccount = accountId;
            }

            try
            {
                using (operations?.Begin())
                {
                    long? account = authentication.Account(authorization);
                    UpdateNoticeSubscription(account);
                    if (account is long authenticatedAccount)
                    {
                        _ = requests.UserLicenseNotice(authenticatedAccount, licenseNotices);
                    }
                }

                while (await timer.WaitForNextTickAsync(stopping.Token))
                {
                    using var operation = operations?.Begin();
                    long? authenticatedAccount = authentication.Account(authorization);
                    UpdateNoticeSubscription(authenticatedAccount);
                    if (authenticatedAccount is not long account)
                    {
                        skinNotices = new();
                        plexNotices = new();
                        licenseNotices = new();
                        continue;
                    }
                    foreach (
                        var notice in requests
                            .DrainPendingNotices(account)
                            .Concat(requests.SovereigntyNotices(account))
                            .Concat(requests.FactionActivityNotices(account))
                            .Concat(requests.ShipSkinNotices(account, skinNotices))
                    )
                    {
                        await output.WriteAsync(notice, stopping.Token);
                    }
                    if (requests.PlexBalanceNotice(account, plexNotices) is { } plexNotice)
                    {
                        await output.WriteAsync(plexNotice, stopping.Token);
                    }
                    if (requests.UserLicenseNotice(account, licenseNotices) is { } licenseNotice)
                    {
                        await output.WriteAsync(licenseNotice, stopping.Token);
                    }
                }
            }
            finally
            {
                noticeSubscription?.Dispose();
            }
        }
        Task receive = Receive(),
            publish = Publish();
        try
        {
            await await Task.WhenAny(receive, publish);
        }
        finally
        {
            await stopping.CancelAsync();
            await Task.WhenAll(receive, publish).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}

[Injectable]
internal sealed class EventStream : Events.EventsBase
{
    public override Task<Empty> Ping(Empty request, ServerCallContext context) => Task.FromResult(new Empty());

    public override async Task Publish(IAsyncStreamReader<Event> input, IServerStreamWriter<Empty> output, ServerCallContext context)
    {
        await context.WriteResponseHeadersAsync(new Metadata());
        while (await input.MoveNext(context.CancellationToken))
        {
            await output.WriteAsync(new Empty());
        }
    }
}
