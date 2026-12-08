using System.IO.Pipes;
using System.Text;

namespace AllInOne.Core.Shell;

/// <summary>
/// Regroupe les fichiers d'une même action lancée depuis le clic droit. L'Explorateur démarre LocalConvert une fois par
/// fichier sélectionné : le premier lancement devient le « principal » (il affiche la fenêtre de progression) et les
/// suivants lui transmettent leur fichier par un canal nommé, puis se ferment tout de suite.
/// </summary>
public sealed class FileQueue : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private Task? _server;

    private readonly object _lock = new();
    private readonly List<string> _buffer = new();
    private Action<IReadOnlyList<string>>? _handler;

    /// <summary>
    /// Fichiers reçus des autres lancements (appelé sur un thread du canal). Ceux arrivés avant l'abonnement
    /// (pendant le démarrage de l'interface) sont gardés et transmis dès l'abonnement.
    /// </summary>
    public event Action<IReadOnlyList<string>>? Received
    {
        add
        {
            string[] pending;
            lock (_lock)
            {
                _handler += value;
                pending = _buffer.ToArray();
                _buffer.Clear();
            }
            if (pending.Length > 0) value?.Invoke(pending);
        }
        remove { lock (_lock) _handler -= value; }
    }

    private void Deliver(IReadOnlyList<string> files)
    {
        Action<IReadOnlyList<string>>? handler;
        lock (_lock)
        {
            handler = _handler;
            if (handler is null) { _buffer.AddRange(files); return; }
        }
        handler(files);
    }

    private FileQueue(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    private static string Name(string key) =>
        $"LocalConvert-{Environment.UserName}-{key}".Replace('\\', '_').Replace('/', '_');

    /// <summary>
    /// Rejoint la file <paramref name="key"/>. Renvoie la file si ce lancement est le principal (à garder jusqu'à la fin,
    /// puis à libérer avec Dispose sur le même thread), ou null si les fichiers ont été confiés au lancement principal.
    /// </summary>
    public static FileQueue? Join(string key, IReadOnlyList<string> files, TimeSpan? timeout = null)
    {
        var name = "LocalConvert-" + Hash(Name(key));
        var mutex = new Mutex(false, name);
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (true)
        {
            bool owned;
            try { owned = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { owned = true; } // le précédent principal s'est arrêté sans la libérer
            if (owned)
            {
                var queue = new FileQueue(mutex, name);
                queue.StartServer();
                return queue;
            }
            if (TrySend(name, files)) { mutex.Dispose(); return null; }
            // Le principal démarre (canal pas encore ouvert) ou se termine (mutex pas encore libéré) : on réessaie.
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("LocalConvert : impossible de rejoindre la conversion en cours.");
            Thread.Sleep(100);
        }
    }

    /// <summary>
    /// Envoie les fichiers au principal : un chemin par ligne, puis une ligne vide. Le principal répond par un octet
    /// une fois la liste reçue ; sans réponse, l'envoi est considéré comme raté (et sera retenté).
    /// </summary>
    private static bool TrySend(string pipeName, IReadOnlyList<string> files)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(500);
            var bytes = Encoding.UTF8.GetBytes(string.Join('\n', files) + "\n\n");
            client.Write(bytes);
            client.Flush();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var ack = new byte[1];
            return client.ReadAsync(ack, timeout.Token).AsTask().GetAwaiter().GetResult() == 1 && ack[0] == Ack;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
    }

    private const byte Ack = 0x06;

    private NamedPipeServerStream CreateServer() =>
        new(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

    private void StartServer()
    {
        var token = _stop.Token;
        // Une instance du canal attend toujours : la suivante est créée avant de traiter la connexion en cours,
        // pour qu'un lancement qui arrive pendant ce temps trouve quelqu'un à qui parler.
        var server = CreateServer();
        _server = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await server.WaitForConnectionAsync(token);
                    var current = server;
                    server = CreateServer();
                    _ = HandleAsync(current, token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                await server.DisposeAsync();
            }
        });
    }

    private async Task HandleAsync(NamedPipeServerStream connection, CancellationToken token)
    {
        try
        {
            await using (connection)
            {
                using var reader = new StreamReader(connection, Encoding.UTF8, leaveOpen: true);
                var files = new List<string>();
                while (await reader.ReadLineAsync(token) is { Length: > 0 } line) files.Add(line.Trim());
                connection.WriteByte(Ack);
                await connection.FlushAsync(token);
                if (files.Count > 0) Deliver(files);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // Client parti en cours de route : il réessaiera.
        }
    }

    /// <summary>Nom court et sans caractère spécial pour le mutex (les noms d'utilisateur peuvent contenir de tout).</summary>
    private static string Hash(string text)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes, 0, 12);
    }

    /// <summary>
    /// N'accepte plus de fichiers (fenêtre fermée) : les lancements suivants attendent la fin de ce processus
    /// et deviennent alors le nouveau principal.
    /// </summary>
    public void StopAccepting()
    {
        if (!_stop.IsCancellationRequested) _stop.Cancel();
    }

    public void Dispose()
    {
        StopAccepting();
        try { _server?.Wait(1000); } catch (AggregateException) { /* arrêt du serveur */ }
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { /* pas détenu par ce thread */ }
        _mutex.Dispose();
        _stop.Dispose();
    }
}
