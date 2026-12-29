using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Multiball.Core;

namespace Multiball.Web;

/// <summary>
/// The companion (R-REM-*): a small web server inside the app, on the home network. It serves the companion page
/// (embedded files) and a JSON API; everything but pairing needs a paired device's token (an HttpOnly cookie, or
/// "Authorization: Bearer"). Changes need the "X-Multiball" header too, which a page on another site cannot send.
/// </summary>
public sealed class CompanionServer : IAsyncDisposable
{
    public const string Cookie = "mb_token";
    readonly WebApplication _app;
    readonly ICompanionBackend _backend;
    readonly Pairing _pairing;
    readonly LiveHub _hub;
    readonly Uploads _uploads;

    public LiveHub Hub => _hub;
    public Pairing Pairing => _pairing;
    public int Port { get; }

    CompanionServer(WebApplication app, ICompanionBackend backend, Pairing pairing, LiveHub hub, Uploads uploads, int port)
    {
        _app = app; _backend = backend; _pairing = pairing; _hub = hub; _uploads = uploads; Port = port;
    }

    public static async Task<CompanionServer> Start(int port, ICompanionBackend backend, Pairing pairing, LiveHub hub, Uploads uploads, bool loopbackOnly = false)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new LogBridge());
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.UseKestrel(k =>
        {
            if (loopbackOnly) k.ListenLocalhost(port); else k.ListenAnyIP(port);
            k.Limits.MaxRequestBodySize = 1 << 20;
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        });
        var app = builder.Build();
        var server = new CompanionServer(app, backend, pairing, hub, uploads, port);
        server.Map();
        await app.StartAsync();
        Log.Info($"companion listening on port {port}{(loopbackOnly ? " (this PC only)" : "")}");
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await _app.StopAsync(cts.Token); } catch { }
        await _app.DisposeAsync();
    }

    // ------------------------------------------------------------------ routes

    void Map()
    {
        var app = _app;
        var machine = Environment.MachineName;
        app.Use(async (ctx, next) =>
        {
            if (!HostCheck.Allowed(ctx.Request.Host.Host, machine))
            {
                ctx.Response.StatusCode = 400;
                ctx.Response.ContentType = "text/plain";
                await ctx.Response.WriteAsync("Open the companion by this PC's address or name.");
                return;
            }
            await next();
        });
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            var path = ctx.Request.Path.Value ?? "/";
            if (!path.StartsWith("/api/")) { await next(); return; }
            if (path is "/api/me" or "/api/pair" or "/api/pair/request") { await next(); return; }
            var device = Authenticate(ctx);
            if (device == null) { ctx.Response.StatusCode = 401; await ctx.Response.WriteAsJsonAsync(new { error = "not paired" }); return; }
            if (!HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Headers.ContainsKey("X-Multiball"))
            { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { error = "missing X-Multiball header" }); return; }
            ctx.Items["device"] = device;
            await next();
        });

        // Pairing
        app.MapGet("/api/me", (HttpContext ctx) =>
        {
            var d = Authenticate(ctx);
            return Results.Json(new { paired = d != null, device = d == null ? null : new { d.Id, d.Name }, cabinet = Environment.MachineName });
        });
        app.MapPost("/api/pair/request", (HttpContext ctx) =>
        {
            var (code, wait) = _pairing.RequestCode();
            if (code == null)
            {
                var secs = (int)Math.Ceiling(wait.TotalSeconds);
                ctx.Response.Headers.RetryAfter = secs.ToString();
                var when = secs < 90 ? $"{secs} seconds" : $"{(int)Math.Ceiling(secs / 60.0)} minutes";
                return Results.Json(new { error = $"A new code cannot be shown yet. Try again in {when}, or start pairing on the cabinet." }, statusCode: 429);
            }
            _backend.ShowPairingCode(code, _pairing.CurrentCode!.Value.Expires);
            Log.Info($"pairing code shown on the cabinet (asked by {ctx.Connection.RemoteIpAddress})");
            return Results.Json(new { ok = true });
        });
        app.MapPost("/api/pair", async (HttpContext ctx) =>
        {
            var body = await Body<PairRequest>(ctx);
            var r = _pairing.Pair(body?.Code ?? "", body?.Name ?? "", ctx.Connection.RemoteIpAddress?.ToString());
            if (r == null) return Results.Json(new { error = "That code is not right or has expired. Show a new one on the cabinet." }, statusCode: 400);
            ctx.Response.Cookies.Append(Cookie, r.Value.Token, new CookieOptions
            {
                HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = ctx.Request.IsHttps, Path = "/",
                MaxAge = TimeSpan.FromDays(3650), IsEssential = true,
            });
            _backend.ShowPairingCode("", DateTime.MinValue); // take the code off the cabinet
            _hub.Changed("devices");
            return Results.Json(new { device = new { r.Value.Device.Id, r.Value.Device.Name }, token = r.Value.Token });
        });

        // Devices
        app.MapGet("/api/devices", (HttpContext ctx) => Results.Json(_pairing.Devices().Select(d => new
        { d.Id, d.Name, d.Created, d.LastSeen, d.LastAddress, current = d.Id == Me(ctx).Id })));
        app.MapDelete("/api/devices/{id}", (string id) =>
        {
            if (!_pairing.Remove(id)) return Results.NotFound();
            _hub.Drop(id);
            _hub.Changed("devices");
            return Results.Json(new { ok = true });
        });
        app.MapPatch("/api/devices/{id}", async (HttpContext ctx, string id) =>
        {
            var body = await Body<RenameRequest>(ctx);
            if (!_pairing.Rename(id, body?.Name ?? "")) return Results.BadRequest();
            _hub.Changed("devices");
            return Results.Json(new { ok = true });
        });
        app.MapPost("/api/devices/pair", () =>
        {
            var code = _pairing.NewCode();
            var exp = _pairing.CurrentCode!.Value.Expires;
            _backend.ShowPairingCode(code, exp);
            return Results.Json(new { code, expires = exp });
        });

        // Status, library, problems
        app.MapGet("/api/status", async () => Results.Json(await _backend.Status()));
        app.MapGet("/api/library", async () => Results.Json(await _backend.Library()));
        app.MapPatch("/api/games/{id}", async (HttpContext ctx, string id) =>
            Done(await _backend.UpdateGame(id, await Body<GamePatch>(ctx) ?? new()), "library"));
        app.MapPut("/api/wheel", async (HttpContext ctx, CancellationToken _) =>
            Done(await _backend.SetWheel(await Body<WheelLayout>(ctx) ?? new()), "library"));
        app.MapPost("/api/order/{what}", async (HttpContext ctx, string what) =>
            Done(await _backend.Order(what, await Body<List<string>>(ctx) ?? new()), "library"));
        app.MapPatch("/api/lists/{id}", async (HttpContext ctx, string id) =>
            Done(await _backend.UpdateList(id, await Body<ListPatch>(ctx) ?? new()), "library"));
        app.MapPost("/api/playlists", async (HttpContext ctx) =>
        {
            var (error, id) = await _backend.SavePlaylist(null, await Body<PlaylistDto>(ctx) ?? new());
            if (error != null) return Results.Json(new { error }, statusCode: 400);
            _hub.Changed("library");
            return Results.Json(new { id });
        });
        app.MapPut("/api/playlists/{id}", async (HttpContext ctx, string id) =>
        {
            var (error, _) = await _backend.SavePlaylist(id, await Body<PlaylistDto>(ctx) ?? new());
            return Done(error, "library");
        });
        app.MapDelete("/api/playlists/{id}", async (string id) => Done(await _backend.DeletePlaylist(id), "library"));
        app.MapGet("/api/playlists/{id}/export", async (string id) =>
            await _backend.ExportPlaylist(id) is { } f ? Results.Json(f) : Results.NotFound());
        app.MapPost("/api/playlists/{id}/save-to-folder", async (string id) =>
        {
            var (error, path) = await _backend.SavePlaylistToFolder(id);
            if (error != null) return Results.Json(new { error }, statusCode: 400);
            _hub.Changed("library");
            return Results.Json(new { path });
        });
        app.MapPost("/api/playlists/{id}/copy", async (string id) =>
        {
            var (error, copy) = await _backend.CopyPlaylist(id);
            if (error != null) return Results.Json(new { error }, statusCode: 400);
            _hub.Changed("library");
            return Results.Json(new { id = copy });
        });
        app.MapPost("/api/playlists/import", async (HttpContext ctx) =>
        {
            var file = await Body<PlaylistFile>(ctx);
            if (file == null) return Results.Json(new { error = "This is not a Multiball Launcher playlist file." }, statusCode: 400);
            var r = await _backend.ImportPlaylist(file);
            if (r.Error != null) return Results.Json(new { error = r.Error }, statusCode: 400);
            _hub.Changed("library");
            return Results.Json(new { id = r.Playlist!.Id, name = r.Playlist.Name, matched = r.Matched, missing = r.Missing });
        });
        // Updates: state, the ring, and a check now.
        app.MapGet("/api/update", async () => Results.Json(await _backend.Update()));
        app.MapPut("/api/update", async (HttpContext ctx) =>
        {
            var o = await Body<UpdateRingDto>(ctx);
            return Done(o?.StartWithWindows is { } start ? await _backend.SetStartWithWindows(start) : await _backend.SetUpdateRing(o?.Ring ?? ""), "update", "problems");
        });
        app.MapPost("/api/update/check", async () => { var r = await _backend.CheckUpdates(); _hub.Changed("update"); return Results.Json(r); });
        app.MapGet("/api/problems", async () => Results.Json(await _backend.Problems()));
        app.MapPost("/api/problems/seen", async () => { await _backend.MarkProblemsSeen(); _hub.Changed("status"); return Results.Json(new { ok = true }); });
        app.MapPost("/api/games/{id}/show-again", async (string id) => Done(await _backend.ShowAgain(id), "library", "problems", "status"));
        app.MapPost("/api/health", async () =>
        {
            var r = await _backend.RunHealth();
            _hub.Changed("problems"); _hub.Changed("status");
            return Results.Json(r);
        });
        app.MapGet("/api/media/{id}/{type}", async (HttpContext ctx, string id, string type, int? w) =>
        {
            var bytes = await _backend.Thumbnail(id, type, Math.Clamp(w ?? 240, 32, 1600));
            if (bytes == null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "private, max-age=300";
            return Results.Bytes(bytes, "image/webp");
        });
        // Deletes a captured still so it is taken again the next time the game is played.
        app.MapDelete("/api/media/{id}/{type}", async (string id, string type) => Done(await _backend.Retake(id, type), "library"));
        app.MapGet("/api/report", async () =>
        {
            var path = await _backend.WriteReport();
            return Results.File(path, "application/zip", Path.GetFileName(path));
        });
        app.MapPost("/api/actions/{name}", async (string name) => Done(await _backend.Action(name), "status"));
        app.MapPost("/api/logout", (HttpContext ctx) =>
        {
            var me = Me(ctx);
            _pairing.Remove(me.Id);
            _hub.Drop(me.Id);
            _hub.Changed("devices");
            ctx.Response.Cookies.Delete(Cookie);
            return Results.Json(new { ok = true });
        });

        MapFiles(app);

        app.Map("/api/live", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await _hub.Serve(ws, Me(ctx).Id, ctx.RequestAborted);
        });

        app.MapFallback("{*path}", async (HttpContext ctx) => // not the default pattern, which skips paths with a file extension
        {
            var path = ctx.Request.Path.Value ?? "/";
            if (path.StartsWith("/api/")) { ctx.Response.StatusCode = 404; return; }
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)) { ctx.Response.StatusCode = 405; return; }
            var (bytes, type) = Asset(path) ?? Asset("/index.html")!.Value; // the page handles its own views
            ctx.Response.ContentType = type;
            ctx.Response.Headers.CacheControl = "no-cache";
            if (type.StartsWith("text/html"))
                ctx.Response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; connect-src 'self' ws: wss:";
            await ctx.Response.Body.WriteAsync(bytes);
        });
    }

    // ------------------------------------------------------------------ uploads, game setup, files, archive

    void MapFiles(WebApplication app)
    {
        app.MapGet("/api/uploads", () => Results.Json(_uploads.All()));
        app.MapPost("/api/uploads", async (HttpContext ctx, CancellationToken _) =>
        {
            var body = await Body<NewUpload>(ctx);
            if (body == null) return Results.BadRequest();
            try
            {
                var u = _uploads.Create(body.Name, body.Size, Me(ctx).Name);
                _hub.Changed("uploads");
                return Results.Json(u);
            }
            catch (InvalidOperationException e) { return Results.Json(new { error = e.Message }, statusCode: 400); }
        });
        app.MapGet("/api/uploads/{id}", (string id) => _uploads.Get(id) is { } u ? Results.Json(u) : Results.NotFound());
        app.MapPut("/api/uploads/{id}", async (HttpContext ctx, string id, long offset) =>
        {
            var limit = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = Uploads.MaxChunk + 4096;
            try
            {
                var received = await _uploads.WriteChunk(id, offset, ctx.Request.Body, ctx.Request.Headers["X-Chunk-Sha256"].FirstOrDefault(), ctx.RequestAborted);
                _hub.Changed("uploads");
                return Results.Json(new { received });
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException)
            {
                var u = _uploads.Get(id);
                return Results.Json(new { error = e.Message, received = u?.Received ?? 0 }, statusCode: 409);
            }
        });
        app.MapPost("/api/uploads/{id}/complete", async (HttpContext ctx, string id) =>
        {
            var body = await Body<CompleteUpload>(ctx);
            try
            {
                var u = await _uploads.Complete(id, body?.Sha256 ?? "");
                _hub.Changed("uploads");
                return u.State == "ready" ? Results.Json(u) : Results.Json(new { error = u.Error }, statusCode: 400);
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (InvalidOperationException e) { return Results.Json(new { error = e.Message }, statusCode: 409); }
        });
        app.MapDelete("/api/uploads/{id}", (string id) => { _uploads.Delete(id); _hub.Changed("uploads"); return Results.Json(new { ok = true }); });

        app.MapPost("/api/setup/plan", async (HttpContext ctx, CancellationToken _) => Results.Json(await _backend.Plan(await Body<PlanRequest>(ctx) ?? new())));
        app.MapPost("/api/setup/commit", async (HttpContext ctx, CancellationToken _) =>
        {
            var r = await _backend.Commit(await Body<PlanRequest>(ctx) ?? new());
            if (r.Error != null) return Results.Json(r, statusCode: 400);
            _hub.Changed("library"); _hub.Changed("uploads"); _hub.Changed("status");
            return Results.Json(r);
        });
        app.MapPost("/api/lists/{id}/rules", async (HttpContext ctx, string id) =>
            Done(await _backend.AddRule(id, await Body<PlacementRuleDto>(ctx) ?? new("", "")), "library"));
        app.MapDelete("/api/lists/{id}/rules/{index:int}", async (string id, int index) => Done(await _backend.DeleteRule(id, index), "library"));

        app.MapGet("/api/games/{id}/files", async (string id) => await _backend.GameFiles(id) is { } f ? Results.Json(f) : Results.NotFound());
        app.MapGet("/api/games/{id}/about", async (string id) => await _backend.TableAbout(id) is { } a ? Results.Json(a) : Results.NotFound());
        app.MapGet("/api/newer", async () => Results.Json(await _backend.NewerTables()));
        app.MapGet("/api/competitions", async () => Results.Json(await _backend.Competitions()));
        app.MapPut("/api/games/{id}/have", async (string id, HaveDto h) => Done(await _backend.HaveVersion(id, h.Version)));
        app.MapGet("/api/games/{id}/download", async (string id, string path) =>
            await _backend.GameFilePath(id, path) is { } p && File.Exists(p)
                ? Results.File(p, "application/octet-stream", Path.GetFileName(p), enableRangeProcessing: true)
                : Results.NotFound());
        app.MapDelete("/api/games/{id}/files", async (string id, string path) => Done(await _backend.RemoveGameFile(id, path), "library", "archive"));
        app.MapDelete("/api/games/{id}", async (string id, bool? missing) => Done(await _backend.RemoveGame(id, missing == true), "library", "archive"));
        app.MapPost("/api/games/{id}/test", async (string id) => Done(await _backend.TestLaunch(id), "status"));

        app.MapGet("/api/profiles", async () => Results.Json(await _backend.Profiles()));
        app.MapPost("/api/profiles/add", async (ProfileUse u) => Done(await _backend.AddFromProfile(u), "library"));
        app.MapPost("/api/profiles/add-found", async () =>
        {
            var added = await _backend.AddFoundProfiles();
            if (added.Count > 0) _hub.Changed("library");
            return Results.Json(new { added });
        });
        app.MapPost("/api/games/custom", async (CustomGameSpec s) => Done(await _backend.AddCustom(s), "library"));
        app.MapGet("/api/controls", async () => Results.Json(await _backend.Controls()));
        app.MapPost("/api/controls/{button}/learn", async (string button) => Done(await _backend.LearnControl(button), "controls"));
        app.MapDelete("/api/controls/{button}", async (string button, string input) => Done(await _backend.RemoveControl(button, input), "controls"));
        app.MapPost("/api/controls/reset", async () => Done(await _backend.ResetControls(), "controls"));
        app.MapPut("/api/controls/options", async (ControlOptionsDto o) => Done(await _backend.SetControlOptions(o), "controls"));
        app.MapGet("/api/screens", async () => Results.Json(await _backend.Screens()));
        app.MapPut("/api/screens/rotation", async (RotationDto r) => Done(await _backend.SetScreenRotation(r.Degrees), "screens"));
        app.MapPost("/api/screens/identify", async () => Done(await _backend.IdentifyScreens(), "screens"));
        app.MapPost("/api/screens/find", async () => Done(await _backend.FindScreensAgain(), "screens"));
        app.MapPut("/api/screens/options", async (ScreenOptionsDto o) => Done(await _backend.SetScreenOptions(o), "screens"));
        app.MapPost("/api/screens/remember", async () => Done(await _backend.RememberScreenSettings(), "screens"));
        app.MapPut("/api/screens/{role}", async (string role, ScreenChoiceDto c) => Done(await _backend.SetScreen(role, c.DevicePath), "screens"));
        app.MapDelete("/api/lists/{id}", async (string id) => Done(await _backend.RemoveList(id), "library"));
        app.MapGet("/api/lists/{id}/setup", async (string id) => await _backend.ListSetup(id) is { } s ? Results.Json(s) : Results.NotFound());
        app.MapPut("/api/lists/{id}/setup", async (string id, ListSetup s) => Done(await _backend.SaveListSetup(id, s), "library"));
        app.MapPost("/api/lists/{id}/profile", async (string id, ProfileUse u) => Done(await _backend.LinkProfile(id, u), "library"));
        app.MapPost("/api/lists/{id}/profile/setup", async (string id) => Done(await _backend.UseProfileSetup(id), "library"));

        app.MapGet("/api/pictures",async () => Results.Json(await _backend.PictureScopes()));
        app.MapPost("/api/pictures/run", async (PictureRunRequest r) => Done(await _backend.StartPictures(r.Scope ?? "", r.All), "status"));
        app.MapPost("/api/pictures/stop", async () => Done(await _backend.StopPictures(), "status"));

        app.MapGet("/api/archive", async () => Results.Json(await _backend.Archive()));
        app.MapPost("/api/archive/{id}/restore", async (string id) => Done(await _backend.RestoreArchive(id), "archive", "library"));
        app.MapDelete("/api/archive/{id}", async (string id) => Done(await _backend.DeleteArchive(id), "archive"));
    }

    sealed record NewUpload(string Name, long Size);
    sealed record CompleteUpload(string Sha256);

    IResult Done(string? error, params string[] changed)
    {
        if (error != null) return Results.Json(new { error }, statusCode: 400);
        foreach (var c in changed) _hub.Changed(c);
        return Results.Json(new { ok = true });
    }

    PairedDevice? Authenticate(HttpContext ctx)
    {
        string? token = ctx.Request.Cookies[Cookie];
        var auth = ctx.Request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth[7..].Trim();
        return _pairing.Check(token, ctx.Connection.RemoteIpAddress?.ToString());
    }

    static PairedDevice Me(HttpContext ctx) => (PairedDevice)ctx.Items["device"]!;

    static readonly JsonSerializerOptions BodyOptions = new() { PropertyNameCaseInsensitive = true };

    static async Task<T?> Body<T>(HttpContext ctx) where T : class
    {
        try { return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, BodyOptions); }
        catch (JsonException) { return null; }
    }

    // ------------------------------------------------------------------ embedded page

    static readonly Assembly Self = typeof(CompanionServer).Assembly;
    static readonly Dictionary<string, string> ResourceNames = Self.GetManifestResourceNames()
        .Where(n => n.StartsWith("wwwroot", StringComparison.Ordinal))
        .ToDictionary(n => n.Replace('\\', '/')["wwwroot".Length..], n => n, StringComparer.OrdinalIgnoreCase);

    static (byte[] Bytes, string Type)? Asset(string path)
    {
        if (path == "/") path = "/index.html";
        if (!ResourceNames.TryGetValue(path, out var name)) return null;
        using var s = Self.GetManifestResourceStream(name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".json" or ".webmanifest" => "application/manifest+json",
            _ => "application/octet-stream",
        };
        return (ms.ToArray(), type);
    }

    sealed record PairRequest(string Code, string Name);
    sealed record RenameRequest(string Name);

    sealed class LogBridge : ILoggerProvider
    {
        public ILogger CreateLogger(string category) => new L(category);
        public void Dispose() { }
        sealed class L(string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> fmt)
            {
                var msg = $"web {category}: {fmt(state, e)}{(e != null ? " " + e.Message : "")}";
                if (level >= LogLevel.Error) Core.Log.Error(msg); else Core.Log.Warn(msg);
            }
        }
    }
}
