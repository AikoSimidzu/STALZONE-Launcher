using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using csdl;
using SCXLauncher.Services;

namespace SCXLauncher
{
    public partial class App : Application
    {
        private static readonly object CrashLogLock = new();

        private SingleInstance? _singleInstance;

        public App()
        {
            DispatcherUnhandledException += (_, e) =>
            {
                LogCrash(e.Exception);
                e.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                LogCrash(e.ExceptionObject as Exception);

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                LogCrash(e.Exception);
                e.SetObserved();
            };
        }

        private static void LogCrash(Exception? exception)
        {
            try
            {
                lock (CrashLogLock)
                {
                    File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "crash.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
                        (exception?.ToString() ?? "unknown exception") + Environment.NewLine);
                }
            }
            catch
            {
                // логирование не должно мешать закрытию
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            if (e.Args.Contains("--hwid"))
            {
                var path = Path.Combine(AppContext.BaseDirectory, "hwid.txt");
                var input = HwidProvider.BuildHashInputForDebug();
                File.WriteAllText(path, HwidProvider.Get() + Environment.NewLine + Encoding.UTF8.GetString(input));
                Shutdown();
                return;
            }

            if (e.Args.Contains("--meta"))
            {
                Task.Run(RunMetaDiagnostics).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--verify"))
            {
                Task.Run(RunVerifyTest).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--dl"))
            {
                Task.Run(RunDownloadTest).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--real"))
            {
                Task.Run(() => RunRealDownloadTest(e.Args.Contains("--web"))).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--big"))
            {
                Task.Run(() => RunRealDownloadTest(big: true)).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--resume"))
            {
                Task.Run(() => RunRealDownloadTest(big: true, resume: true)).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--selftest"))
            {
                RunSelfTest();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--dlfull"))
            {
                Task.Run(() => RunFullDownloadTest(false)).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--dlcancel"))
            {
                Task.Run(() => RunFullDownloadTest(true)).GetAwaiter().GetResult();
                Shutdown();
                return;
            }

            if (e.Args.Contains("--dlcancelui"))
            {
                RunFullDownloadTestOnDispatcher(true);
                Shutdown();
                return;
            }

            var url = e.Args.FirstOrDefault(arg =>
                arg.StartsWith("exbo://", StringComparison.OrdinalIgnoreCase));

            _singleInstance = new SingleInstance();
            if (!_singleInstance.IsOwner)
            {
                // Второй процесс: отдаём ссылку/фокус первому и выходим.
                SingleInstance.TrySend(url ?? "activate");
                Shutdown();
                return;
            }

            SteamProtocol.EnsureRegistered();
            _singleInstance.StartServer(message =>
                Dispatcher.BeginInvoke(new Action(() => HandleActivation(message))));

            if (url is not null)
                Dispatcher.BeginInvoke(new Action(() => HandleActivation(url)));

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _singleInstance?.Dispose();
            base.OnExit(e);
        }

        private void HandleActivation(string message)
        {
            SingleInstance.Log("handle: " + message);
            if (message.StartsWith("exbo://", StringComparison.OrdinalIgnoreCase))
                SteamProtocol.Publish(message);

            if (MainWindow is not { } window)
                return;

            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;

            window.Show();
            window.Activate();
        }

        private static async Task RunVerifyTest()
        {
            var log = Path.Combine(AppContext.BaseDirectory, "verify.log");
            void L(string s) => File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);

            try
            {
                File.WriteAllText(log, "");
                AppStorage.Load();
                var game = new GameService(new ExboApi());
                var downloader = new GameDownloader(new ExboApi(), game);
                var meta = await downloader.LoadMetaAsync("stalcraft", null);
                L($"root={game.ClientDir} files={meta.Files.Count} total={meta.Files.Sum(f => f.Size)}");

                var last = DateTime.MinValue;
                var progress = new Progress<DownloadStatus>(status =>
                {
                    if (DateTime.UtcNow - last < TimeSpan.FromSeconds(2))
                        return;
                    last = DateTime.UtcNow;
                    L($"progress={status.Progress:F1}% done={status.Done}/{status.Total} rate={status.BytesPerSecond} workers={status.Peers}");
                });

                var verifier = new GameVerifier(game, Array.Empty<string>());
                var result = await verifier.VerifyAsync(meta, progress);
                L($"RESULT files={result.Files} ok={result.Ok} missing={result.Missing} badSize={result.BadSize} badHash={result.BadHash} done={result.DoneBytes}/{result.TotalBytes}");
                L("bad=" + string.Join(",", result.BadFiles.Take(20)));
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
        }

        private static void RunMetaDiagnostics()
        {
            var log = Path.Combine(AppContext.BaseDirectory, "meta.log");
            void L(string s) => File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);

            try
            {
                File.WriteAllText(log, "");
                L("start");

                var api = new ExboApi();
                var raw = api.GetTorrentDataAsync("stalcraft").GetAwaiter().GetResult();
                var length = BitConverter.ToInt32(raw, 0);
                byte[] metaBytes;
                using (var input = new MemoryStream(raw, 4, raw.Length - 4))
                using (var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    gzip.CopyTo(output);
                    metaBytes = output.ToArray();
                }

                var meta = TorrentMeta.Parse(metaBytes);
                L($"meta={metaBytes.Length} expected={length} files={meta.Files.Count} pieces={meta.Pieces.Count}");
                L("trackers=" + string.Join(";", meta.Trackers));
                L("maxPath=" + meta.Files.Max(f => f.Path.Length));

                var seeds = new[] { "http://sc-client-ru.cdn77.exbo.net/stalcraft/" };
                var (official, infoHash) = TorrentBuilder.BuildOfficialWithHash(meta, seeds);
                var sorted = TorrentBuilder.BuildSorted(meta, seeds);
                File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "meta.torrent"), sorted);
                File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "meta.official.torrent"), official);

                var torrent = new TorrentInfo(official);
                L("officialInfoHash=" + Convert.ToHexString(infoHash).ToLowerInvariant());
                L($"torrent files={torrent.Files.Count} size={torrent.Metadata.TotalSize} name={torrent.Metadata.Name}");
                L("firstPath=" + torrent.Files.First().Path);
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
        }

        private static void RunFullDownloadTestOnDispatcher(bool cancel)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                try { await RunFullDownloadTest(cancel); }
                finally { frame.Continue = false; }
            });
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }

        private static async Task RunFullDownloadTest(bool cancel)
        {
            var log = Path.Combine(AppContext.BaseDirectory, "dlfull.log");
            var gate = new object();
            void L(string s) { lock (gate) File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine); }
            TcpListener? listener = null;
            try
            {
                File.WriteAllText(log, "");
                var root = Path.Combine(AppContext.BaseDirectory, "dlfull");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(Path.Combine(root, "runtime"));

                AppStorage.Settings.InstallPath = root;
                var downloader = new GameDownloader(new ExboApi(), new GameService(new ExboApi()));

                var fileA = BuildTestBytes(100_000, 1);
                var fileB = BuildTestBytes(50_000, 2);
                var fileC = BuildTestBytes(100_000, 1); // тот же контент, что A
                var contents = new[] { fileA, fileC, fileB };

                var meta = new TorrentMeta
                {
                    Name = "stalcraft",
                    PieceLength = 16384,
                    Comment = "dlfull",
                    Trackers = new List<string>(),
                    Files = new List<TorrentFileEntry>
                    {
                        new() { Path = "stalcraft/a.bin", Size = fileA.Length, Hash = SHA1.HashData(fileA) },
                        new() { Path = "stalcraft/copy/a.bin", Size = fileC.Length, Hash = SHA1.HashData(fileC) },
                        new() { Path = "stalcraft/config/b.bin", Size = fileB.Length, Hash = SHA1.HashData(fileB) }
                    },
                    Pieces = BuildTestPieces(contents, 16384)
                };

                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var server = ServeTestFilesAsync(listener, meta, contents);
                L("server=" + port);

                var progress = new Progress<DownloadStatus>(s =>
                    L($"progress={s.Progress:F1} rate={s.BytesPerSecond} peers={s.Peers} done={s.Done}/{s.Total}"));

                using var cts = new CancellationTokenSource();
                if (cancel) cts.CancelAfter(200);

                try
                {
                    await downloader.DownloadAsync(meta, "test-version", new[] { $"http://127.0.0.1:{port}/" }, progress, cts.Token);
                    L("download done");
                }
                catch (OperationCanceledException)
                {
                    L("cancelled OK");
                }

                if (cancel)
                {
                    // Повторная загрузка в той же сессии: проверяем, что отменённый
                    // торрент корректно отцепился и его можно добавить снова.
                    try
                    {
                        await downloader.DownloadAsync(meta, "test-version",
                            new[] { $"http://127.0.0.1:{port}/" }, progress);
                        L("second download done");
                    }
                    catch (Exception ex)
                    {
                        L("second download failed: " + ex);
                    }
                }

                var a = Path.Combine(root, "runtime", "stalcraft", "a.bin");
                var b = Path.Combine(root, "runtime", "stalcraft", "config", "b.bin");
                var c = Path.Combine(root, "runtime", "stalcraft", "copy", "a.bin");
                L($"a={File.Exists(a)} len={(File.Exists(a) ? new FileInfo(a).Length : -1)}");
                L($"b={File.Exists(b)} len={(File.Exists(b) ? new FileInfo(b).Length : -1)}");
                L($"c={File.Exists(c)} len={(File.Exists(c) ? new FileInfo(c).Length : -1)}");
                L("version=" + (File.Exists(Path.Combine(root, "runtime", "stalcraft.hash"))
                    ? File.ReadAllText(Path.Combine(root, "runtime", "stalcraft.hash"))
                    : "<none>"));

                listener.Stop();
                try { await server; } catch { }
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
            finally
            {
                listener?.Stop();
            }
        }

        private static byte[] BuildTestBytes(int length, int seed)
        {
            var data = new byte[length];
            var random = new Random(seed);
            random.NextBytes(data);
            return data;
        }

        private static List<byte[]> BuildTestPieces(byte[][] files, int pieceLength)
        {
            var all = files.SelectMany(x => x).ToArray();
            var pieces = new List<byte[]>();
            for (var offset = 0; offset < all.Length; offset += pieceLength)
            {
                var length = Math.Min(pieceLength, all.Length - offset);
                pieces.Add(SHA1.HashData(all.AsSpan(offset, length)));
            }
            return pieces;
        }

        private static async Task ServeTestFilesAsync(TcpListener listener, TorrentMeta meta, byte[][] contents)
        {
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); }
                catch { return; }

                _ = Task.Run(async () =>
                {
                    using var c = client;
                    using var stream = c.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                    var requestLine = await reader.ReadLineAsync();
                    if (requestLine is null) return;

                    string? range = null;
                    string? line;
                    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                    {
                        if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                            range = line["Range:".Length..].Trim();
                    }

                    var parts = requestLine.Split(' ');
                    if (parts.Length < 2) return;
                    var path = Uri.UnescapeDataString(parts[1].TrimStart('/'));
                    var segment = path.Split('/').Last();

                    var index = -1;
                    for (var i = 0; i < meta.Files.Count; i++)
                    {
                        if (string.Equals(HashToHex(meta.Files[i].Hash), segment, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }

                    if (index < 0)
                    {
                        var notFound = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(notFound);
                        return;
                    }

                    var data = contents[index];
                    var start = 0;
                    var end = data.Length - 1;
                    if (range is not null && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                    {
                        var spec = range["bytes=".Length..];
                        var dash = spec.IndexOf('-');
                        if (dash >= 0)
                        {
                            if (dash > 0) start = int.Parse(spec[..dash]);
                            var tail = spec[(dash + 1)..];
                            if (tail.Length > 0) end = Math.Min(end, int.Parse(tail));
                        }
                    }

                    var length = Math.Max(0, end - start + 1);
                    var header = (range is null
                        ? $"HTTP/1.1 200 OK\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n"
                        : $"HTTP/1.1 206 Partial Content\r\nContent-Length: {length}\r\nContent-Range: bytes {start}-{end}/{data.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
                    if (!requestLine.StartsWith("HEAD ", StringComparison.OrdinalIgnoreCase))
                        await stream.WriteAsync(data.AsMemory(start, length));
                });
            }
        }

        private static string HashToHex(byte[] hash)
        {
            var hex = Convert.ToHexString(hash).TrimStart('0').ToLowerInvariant();
            return hex.Length == 0 ? "0" : hex;
        }

        private static void RunSelfTest()
        {
            var log = Path.Combine(AppContext.BaseDirectory, "selftest.log");
            void L(string s) => File.AppendAllText(log, s + Environment.NewLine);
            try
            {
                File.WriteAllText(log, "");
                var root = Path.Combine(AppContext.BaseDirectory, "selftest");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(Path.Combine(root, "runtime", "stalcraft", "config"));

                File.WriteAllText(Path.Combine(root, "runtime", "stalcraft", "a.txt"), "hello");
                File.WriteAllText(Path.Combine(root, "runtime", "stalcraft", "config", "b.txt"), "world");

                AppStorage.Settings.InstallPath = root;
                var game = new GameService(new ExboApi());
                var downloader = new GameDownloader(new ExboApi(), game);

                var meta = new TorrentMeta
                {
                    Name = "stalcraft",
                    PieceLength = 16384,
                    Comment = "selftest",
                    Trackers = new List<string> { "http://tracker/announce" },
                    Files = new List<TorrentFileEntry>
                    {
                        new() { Path = "stalcraft/a.txt", Size = 5, Hash = Enumerable.Repeat((byte)0xAA, 20).ToArray() },
                        new() { Path = "stalcraft/config/b.txt", Size = 5, Hash = Enumerable.Repeat((byte)0xBB, 20).ToArray() }
                    },
                    Pieces = new List<byte[]> { new byte[20] }
                };

                var (torrentBytes, _) = TorrentBuilder.BuildOfficialWithHash(meta, new[] { "http://seed/" });
                var info = new TorrentInfo(torrentBytes);
                var files = info.Files.ToList();
                L($"torrent files={files.Count}");

                var prepare = typeof(GameDownloader).GetMethod("PrepareExistingFiles",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var move = typeof(GameDownloader).GetMethod("MoveDownloadedFiles",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

                prepare.Invoke(downloader, new object[] { meta, files, CancellationToken.None });
                L($"hash0 exists={File.Exists(Path.Combine(root, "runtime", files[0].Path))}");
                L($"hash1 exists={File.Exists(Path.Combine(root, "runtime", files[1].Path))}");
                L($"hash0 content={File.ReadAllText(Path.Combine(root, "runtime", files[0].Path))}");

                move.Invoke(downloader, new object[] { meta, files, CancellationToken.None });
                L($"a exists={File.Exists(Path.Combine(root, "runtime", "stalcraft", "a.txt"))} content={File.ReadAllText(Path.Combine(root, "runtime", "stalcraft", "a.txt"))}");
                L($"b exists={File.Exists(Path.Combine(root, "runtime", "stalcraft", "config", "b.txt"))} content={File.ReadAllText(Path.Combine(root, "runtime", "stalcraft", "config", "b.txt"))}");
                L($"hash0 after={File.Exists(Path.Combine(root, "runtime", files[0].Path))}");
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
        }

        private static async Task RunDownloadTest()
        {
            var log = Path.Combine(AppContext.BaseDirectory, "dl.log");
            void L(string s) => File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);
            try
            {
                File.WriteAllText(log, "");

                var api = new ExboApi();
                var raw = await api.GetTorrentDataAsync("stalcraft");
                var length = BitConverter.ToInt32(raw, 0);
                byte[] metaBytes;
                using (var input = new MemoryStream(raw, 4, raw.Length - 4))
                using (var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    await gzip.CopyToAsync(output);
                    metaBytes = output.ToArray();
                }

                var meta = TorrentMeta.Parse(metaBytes);
                var seeds = new[] { "http://m-cdn.exbo.net/stalcraft/" };
                var (official, infoHash) = TorrentBuilder.BuildOfficialWithHash(meta, seeds);
                var info = new TorrentInfo(official);
                L($"raw={raw.Length} length={length}");
                L("infoHash=" + Convert.ToHexString(infoHash).ToLowerInvariant());
                L($"files={info.Files.Count} size={info.Metadata.TotalSize} name={info.Metadata.Name}");

                var save = Path.Combine(AppContext.BaseDirectory, "dl_test");
                Directory.CreateDirectory(save);

                var client = new TorrentClient(new TorrentClientConfig
                {
                    ForceEncryption = false,
                    MaxConnections = 300
                });
                GC.SuppressFinalize(client);
                var manager = client.AttachTorrent(info, save);
                manager.Start();

                for (var i = 0; i < 120; i++)
                {
                    await Task.Delay(1000);
                    if (i % 5 == 0)
                    {
                        var st = manager.GetCurrentStatus();
                        L($"progress={st.Progress:F4} dl={st.BytesDownloaded} rate={st.DownloadRate} peers={st.PeerCount} seeds={st.SeedCount} state={st.State}");
                    }
                    if (manager.GetCurrentStatus().BytesDownloaded > 0) break;
                }

                try { client.DetachTorrent(manager); } catch { }
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
        }

        /// <summary>
        /// Настоящая загрузка: несколько реальных файлов с m-cdn через тот же
        /// GameDownloader, что использует UI (проверка путей, хэшей и переноса).
        /// </summary>
        private static async Task RunRealDownloadTest(bool webOnly = false, bool big = false, bool resume = false)
        {
            var log = Path.Combine(AppContext.BaseDirectory, "real.log");
            var sync = new object();
            void L(string s)
            {
                lock (sync) File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);
            }

            try
            {
                File.WriteAllText(log, "");

                var api = new ExboApi();
                var raw = await api.GetTorrentDataAsync("stalcraft");
                var length = BitConverter.ToInt32(raw, 0);
                byte[] metaBytes;
                using (var input = new MemoryStream(raw, 4, raw.Length - 4))
                using (var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    await gzip.CopyToAsync(output);
                    metaBytes = output.ToArray();
                }

                var meta = TorrentMeta.Parse(metaBytes);
                var version = Convert.ToHexString(SHA1.HashData(metaBytes)).ToLowerInvariant();
                L($"raw={raw.Length} length={length} meta={metaBytes.Length} version={version} files={meta.Files.Count} total={meta.Files.Sum(f => f.Size)} webOnly={webOnly}");

                var seeds = new[] { "http://m-cdn.exbo.net/stalcraft/" };
                var (torrentBytes, infoHash) = TorrentBuilder.BuildOfficialWithHash(meta, seeds);
                var info = new TorrentInfo(torrentBytes);
                var torrentFiles = info.Files.ToList();
                L("infoHash=" + Convert.ToHexString(infoHash).ToLowerInvariant());

                List<int> candidates;
                if (big || resume)
                {
                    candidates = Enumerable.Range(0, meta.Files.Count)
                        .Where(i => meta.Files[i].Size > 100_000_000)
                        .Where(i => !IsExcludedForTest(meta.Files[i].Path))
                        .Where(i => torrentFiles[i].Name.All(Uri.IsHexDigit))
                        .OrderByDescending(i => meta.Files[i].Size)
                        .Take(1)
                        .ToList();
                }
                else
                {
                    candidates = Enumerable.Range(0, meta.Files.Count)
                        .Where(i => meta.Files[i].Size is > 500_000 and < 2_000_000)
                        .Where(i => !IsExcludedForTest(meta.Files[i].Path))
                        .Where(i => torrentFiles[i].Name.All(Uri.IsHexDigit))
                        .OrderBy(i => meta.Files[i].Size)
                        .Take(8)
                        .ToList();
                }

                if (candidates.Count == 0)
                {
                    candidates = Enumerable.Range(0, meta.Files.Count)
                        .Where(i => meta.Files[i].Size is > 0 and < 2_000_000)
                        .Where(i => !IsExcludedForTest(meta.Files[i].Path))
                        .Where(i => torrentFiles[i].Name.All(Uri.IsHexDigit))
                        .OrderBy(i => meta.Files[i].Size)
                        .Take(8)
                        .ToList();
                }

                L("selected:");
                foreach (var i in candidates)
                    L($"  {i}: {meta.Files[i].Path} ({meta.Files[i].Size})");

                var root = Path.Combine(AppContext.BaseDirectory, "real_test");
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                AppStorage.Settings.InstallPath = root;

                // Кэш меты, чтобы не тянуть 3.7 МБ повторно и не зависеть от сети в тесте.
                var runtime = Path.Combine(root, "runtime");
                Directory.CreateDirectory(runtime);
                await File.WriteAllBytesAsync(Path.Combine(runtime, "stalcraft.torrent.bin"), metaBytes);

                var game = new GameService(new ExboApi());
                var downloader = new GameDownloader(new ExboApi(), game);
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));

                var lastLog = DateTime.MinValue;
                var progress = new Progress<DownloadStatus>(status =>
                {
                    if (DateTime.UtcNow - lastLog < TimeSpan.FromSeconds(2)) return;
                    lastLog = DateTime.UtcNow;
                    L($"progress={status.Progress:F3}% done={status.Done}/{status.Total} rate={status.BytesPerSecond} peers={status.Peers}");
                });

                var serverInfo = new ServerInfo
                {
                    Id = "stalcraft",
                    Version = version,
                    HttpSeeds = seeds.ToList(),
                    Exclusions = new List<string>()
                };

                if (resume)
                {
                    using var firstCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    try
                    {
                        await downloader.DownloadAsync(meta, version, seeds, progress, firstCts.Token,
                            candidates, useP2P: false);
                        L("first returned (not cancelled)");
                    }
                    catch (OperationCanceledException)
                    {
                        L("first cancelled");
                    }

                    var runtimeDir = Path.Combine(root, "runtime");
                    var temps = Directory.Exists(runtimeDir)
                        ? Directory.GetFiles(runtimeDir, "*.scxpart", SearchOption.AllDirectories)
                        : Array.Empty<string>();
                    var maps = Directory.Exists(runtimeDir)
                        ? Directory.GetFiles(runtimeDir, "*.map", SearchOption.AllDirectories)
                        : Array.Empty<string>();
                    L($"first temps={temps.Length} maps={maps.Length}");
                }

                if (webOnly)
                    await downloader.DownloadAsync(meta, version, seeds, progress, cts.Token, candidates, useP2P: false);
                else
                    await downloader.DownloadAsync(serverInfo, progress, cts.Token, candidates);
                L("download returned");

                foreach (var i in candidates)
                {
                    var relative = meta.Files[i].Path.TrimStart('/');
                    if (relative.StartsWith("stalcraft/", StringComparison.OrdinalIgnoreCase))
                        relative = relative["stalcraft/".Length..];
                    var path = Path.Combine(root, "runtime", "stalcraft", relative.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(path))
                    {
                        L($"MISSING {meta.Files[i].Path}");
                        continue;
                    }

                    var actual = Convert.ToHexString(SHA1.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant();
                    var expected = Convert.ToHexString(meta.Files[i].Hash).ToLowerInvariant();
                    L($"verify {meta.Files[i].Path} {new FileInfo(path).Length}/{meta.Files[i].Size} {(actual == expected ? "OK" : "BAD")}");
                }

                var hashPath = Path.Combine(root, "runtime", "stalcraft.hash");
                L("hash=" + (File.Exists(hashPath) ? File.ReadAllText(hashPath) : "<none>"));
            }
            catch (Exception ex)
            {
                L(ex.ToString());
            }
        }

        private static bool IsExcludedForTest(string path)
        {
            var normalized = path.Replace('\\', '/').TrimStart('/');
            if (normalized.StartsWith("stalcraft/", StringComparison.OrdinalIgnoreCase))
                normalized = normalized["stalcraft/".Length..];

            var exclusions = new[]
            {
                "config", "saves", "logs", "screenshots", "map_cache", "session-recordings",
                "stalzone_rust", "stalcraft.hash", "options.txt", "servers.dat"
            };

            return exclusions.Any(e => normalized.Equals(e, StringComparison.OrdinalIgnoreCase) ||
                                       normalized.StartsWith(e + "/", StringComparison.OrdinalIgnoreCase));
        }
    }
}










