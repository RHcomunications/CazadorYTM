namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Estados posibles de salud de la sesión de YouTube Music.
/// </summary>
public enum SessionHealthStatus
{
    /// <summary>No existe archivo de cookies configurado o accesible.</summary>
    NoFile,
    /// <summary>El archivo existe pero carece de los tokens mínimos de autenticación (<c>LOGIN_INFO</c> / <c>SAPISID</c>).</summary>
    MissingLoginInfo,
    /// <summary>Las cookies de sesión han caducado localmente o fueron rechazadas por la sonda en vivo.</summary>
    Expired,
    /// <summary>Las cookies son válidas localmente pero la sonda en vivo falló por red o portal cautivo.</summary>
    ConnectedOffline,
    /// <summary>Sesión autenticada verificada localmente y mediante sonda en vivo.</summary>
    Connected
}

/// <summary>
/// Resultado inmutable y libre de secretos de una comprobación de sesión de YouTube Music.
/// Nunca almacena valores de cookies ni cabeceras de autenticación.
/// </summary>
/// <param name="Status">Estado resultante de la comprobación de sesión.</param>
/// <param name="AccountName">Nombre de cuenta detectado por la sonda en vivo, si está disponible.</param>
/// <param name="ExpiredAuthCookies">Nombres de las cookies de autenticación expiradas, si las hubiera.</param>
/// <param name="LiveProbeHttpStatus">Código HTTP devuelto por la sonda en vivo, si se ejecutó.</param>
/// <param name="IsLocalExpiration">Indica si la caducidad se determinó localmente sin consulta de red.</param>
/// <param name="IsFileUnreadable">Indica si el archivo de cookies no pudo leerse o excedió el límite de tamaño.</param>
public sealed record SessionHealthResult(
    SessionHealthStatus Status,
    string? AccountName = null,
    IReadOnlyList<string>? ExpiredAuthCookies = null,
    int? LiveProbeHttpStatus = null,
    bool IsLocalExpiration = false,
    bool IsFileUnreadable = false);

/// <summary>
/// Comprobador de salud de sesión de YouTube Music con validación local de expiración/LOGIN_INFO
/// y sonda en vivo ligera con caché TTL y deduplicación single-flight.
/// Inspirado en KeyTune de Eduardo Ferreira (github.com/Ed-Fe/KeyTune, MIT).
/// </summary>
public sealed class SessionHealthService
{
    private static readonly TimeSpan OnlineCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OfflineCacheTtl = TimeSpan.FromSeconds(30);

    /// <summary>Instancia compartida por defecto del servicio de salud de sesión.</summary>
    public static SessionHealthService Instance { get; } = new();

    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<YouTubeMusicSession, CancellationToken, Task<SessionHealthResult>> _liveProbe;
    private readonly object _sync = new();

    private long _generation;
    private CacheEntry? _cached;
    private InFlightEntry? _inFlight;

    private sealed record CacheKey(string NormalizedPath, int AccountIndex, string ContentSha256);
    private sealed record CacheEntry(CacheKey Key, SessionHealthResult Result, DateTimeOffset ExpiresAtUtc);
    private sealed record InFlightEntry(CacheKey Key, long Generation, Task<SessionHealthResult> Task);

    /// <summary>Inicializa el servicio usando el reloj del sistema y la sonda HTTP por defecto.</summary>
    public SessionHealthService()
        : this(null, null)
    {
    }

    /// <summary>Inicializa el servicio con reloj y sonda en vivo inyectables (útil para pruebas).</summary>
    /// <param name="clock">Proveedor de hora UTC opcional.</param>
    /// <param name="liveProbe">Delegado de sonda en vivo opcional.</param>
    public SessionHealthService(
        Func<DateTimeOffset>? clock,
        Func<YouTubeMusicSession, CancellationToken, Task<SessionHealthResult>>? liveProbe)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _liveProbe = liveProbe ?? ((session, ct) => new YouTubeMusicClient(session).ProbeAccountAsync(ct));
    }

    /// <summary>Devuelve el resultado en caché vigente para la ruta e índice de cuenta indicados, o <see langword="null"/> si expiró o no existe.</summary>
    /// <param name="cookiesPath">Ruta al archivo de cookies en formato Netscape.</param>
    /// <param name="accountIndex">Índice de cuenta de Google (por defecto 0).</param>
    /// <returns>Resultado almacenado en caché o <see langword="null"/>.</returns>
    public SessionHealthResult? GetCachedResult(string? cookiesPath, int accountIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(cookiesPath) || !File.Exists(cookiesPath)) return null;
        var norm = NormalizePath(cookiesPath);
        var idx = Math.Max(0, accountIndex);
        var now = _clock();

        CacheEntry? candidate;
        lock (_sync)
        {
            if (_cached == null ||
                _cached.Key.NormalizedPath != norm ||
                _cached.Key.AccountIndex != idx ||
                now >= _cached.ExpiresAtUtc)
            {
                return null;
            }
            candidate = _cached;
        }

        if (!CookieService.TryParseNetscapeFile(cookiesPath, out _, out var currentSha256, out _, out _))
        {
            return null;
        }

        return string.Equals(candidate.Key.ContentSha256, currentSha256, StringComparison.Ordinal)
            ? candidate.Result
            : null;
    }

    /// <summary>
    /// Evaluación local instantánea (sin red ni bloqueos): archivo, LOGIN_INFO, SAPISID/__Secure-3PAPISID,
    /// cookies de sesión primarias y expiración por cookie.
    /// </summary>
    /// <param name="cookiesPath">Ruta al archivo de cookies Netscape.</param>
    /// <param name="accountIndex">Índice de cuenta de Google (por defecto 0).</param>
    /// <param name="now">Marca de tiempo UTC opcional para evaluación determinista.</param>
    /// <returns>Resultado local de salud de la sesión.</returns>
    public SessionHealthResult CheckLocal(string? cookiesPath, int accountIndex = 0, DateTimeOffset? now = null)
    {
        var effectiveNow = now ?? _clock();
        return EvaluateLocal(cookiesPath, accountIndex, effectiveNow, out _, out _);
    }

    /// <summary>
    /// Evaluación completa: validación local + sonda en vivo con caché TTL (5 min conectado/caducado, 30 s sin red)
    /// y deduplicación single-flight por contenido (SHA-256).
    /// </summary>
    /// <param name="cookiesPath">Ruta al archivo de cookies Netscape.</param>
    /// <param name="accountIndex">Índice de cuenta de Google (por defecto 0).</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, ignora el caché vigente y fuerza una sonda nueva.</param>
    /// <param name="cancellationToken">Token de cancelación para la sonda en vivo.</param>
    /// <returns>Resultado completo de salud de la sesión.</returns>
    public async Task<SessionHealthResult> CheckAsync(
        string? cookiesPath,
        int accountIndex = 0,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var now = _clock();
        var localResult = EvaluateLocal(cookiesPath, accountIndex, now, out var session, out var contentSha256);
        if (session == null)
        {
            return localResult;
        }

        var key = new CacheKey(NormalizePath(cookiesPath!), Math.Max(0, accountIndex), contentSha256);
        Task<SessionHealthResult> probeTask;

        lock (_sync)
        {
            if (!forceRefresh &&
                _cached != null &&
                _cached.Key == key &&
                now < _cached.ExpiresAtUtc)
            {
                return _cached.Result;
            }

            if (!forceRefresh &&
                _inFlight != null &&
                _inFlight.Key == key &&
                _inFlight.Generation == _generation &&
                !_inFlight.Task.IsCompleted)
            {
                probeTask = _inFlight.Task;
            }
            else
            {
                if (forceRefresh)
                {
                    _generation++;
                }

                var capturedGen = _generation;
                probeTask = RunLiveProbeAsync(session, key, capturedGen);
                _inFlight = new InFlightEntry(key, capturedGen, probeTask);
            }
        }

        return await probeTask.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Invalida la caché y descarta cualquier sonda en vuelo anterior.
    /// </summary>
    public void Invalidate()
    {
        lock (_sync)
        {
            _generation++;
            _cached = null;
            _inFlight = null;
        }
    }

    private async Task<SessionHealthResult> RunLiveProbeAsync(
        YouTubeMusicSession session,
        CacheKey key,
        long capturedGeneration)
    {
        SessionHealthResult result;
        try
        {
            result = await _liveProbe(session, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        }
        catch
        {
            result = new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        }

        var ttl = result.Status == SessionHealthStatus.ConnectedOffline ? OfflineCacheTtl : OnlineCacheTtl;
        var expiresAt = _clock() + ttl;

        lock (_sync)
        {
            if (_generation == capturedGeneration)
            {
                _cached = new CacheEntry(key, result, expiresAt);
            }

            if (_inFlight != null && _inFlight.Generation == capturedGeneration && _inFlight.Key == key)
            {
                _inFlight = null;
            }
        }

        return result;
    }

    private static SessionHealthResult EvaluateLocal(
        string? cookiesPath,
        int accountIndex,
        DateTimeOffset now,
        out YouTubeMusicSession? session,
        out string contentSha256)
    {
        session = null;
        contentSha256 = string.Empty;

        if (string.IsNullOrWhiteSpace(cookiesPath) || !File.Exists(cookiesPath))
        {
            return new SessionHealthResult(SessionHealthStatus.NoFile);
        }

        if (!CookieService.TryParseNetscapeFile(cookiesPath, out var entries, out contentSha256, out var tooLarge, out var readError))
        {
            return new SessionHealthResult(
                SessionHealthStatus.NoFile,
                IsFileUnreadable: tooLarge || readError);
        }

        session = YouTubeMusicSession.TryCreateFromEntries(entries, accountIndex, now.ToUnixTimeSeconds(), out var localResult);
        return localResult;
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).ToUpperInvariant();
        }
        catch
        {
            return path.Trim().ToUpperInvariant();
        }
    }
}
