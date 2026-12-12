using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Threading;

// Downloads are unprivileged. Neither a URL nor a local archive path is
// accepted from the command line. The elevated process rechecks the same pin.
internal static class EngineerDownload
{
    internal const string Source = "https://github.com/kasyanovea17-crypto/F1-25-Russian/releases/download/engineer-ru-7218-v1/F1-25-Engineer-RU-7218-v1.zip";
    internal const string Archive = "F1-25-Engineer-RU-7218-v1.zip";
    private const int Chunk = 131072;

    internal static string CachePath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(root) || !Path.IsPathRooted(root))
                throw new IOException("Папка локальных данных Windows недоступна.");
            return Path.Combine(root, "Karsvein", "F1RU", "voice", Archive);
        }
    }

    internal static bool Allowed(Uri uri)
    {
        if (uri == null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        string host = uri.Host;
        return host == "github.com" || host == "release-assets.githubusercontent.com" ||
               host == "objects.githubusercontent.com";
    }

    private static void CheckPath(string path)
    {
        for (string p = Path.GetFullPath(path); !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("В пути кэша озвучки обнаружена ссылка.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    // A read lease prevents replacing the verified file while the installer
    // is reading it. Do not create, repair or download anything in this method.
    internal static FileStream OpenVerified(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPath(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, Chunk,
                                  FileOptions.SequentialScan);
        try
        {
            if (file.Length != EngineerBanks.PackBytes)
                throw new InvalidDataException("Размер архива озвучки не совпадает с ожидаемым.");
            using (var hash = SHA256.Create())
            {
                var block = new byte[Chunk];
                int n;
                while ((n = file.Read(block, 0, block.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(block, 0, n, block, 0);
                }
                hash.TransformFinalBlock(block, 0, 0);
                string digest = BitConverter.ToString(hash.Hash).Replace("-", "");
                if (!String.Equals(digest, EngineerBanks.PackSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Архив озвучки не прошёл проверку SHA-256.");
            }
            token.ThrowIfCancellationRequested();
            file.Position = 0;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static bool Ensure(Action<string, long> progress, CancellationToken token)
    {
        return EnsureAt(CachePath, Receive, progress, token);
    }

    // The injected transfer is only for deterministic, offline cache tests.
    // All paths, including a cache hit, must match the compile-time pin.
    internal static bool EnsureAt(string path, Action<Stream, Action<string, long>, CancellationToken> transfer,
                                  Action<string, long> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckPath(path);
        if (File.Exists(path))
        {
            progress("cache", 0);
            try
            {
                using (OpenVerified(path, token)) { }
                return true;
            }
            catch (InvalidDataException) { progress("corrupt", 0); }
        }

        string directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        CheckPath(path);
        string part = path + "." + Guid.NewGuid().ToString("N") + ".part";
        bool owned = false;
        try
        {
            using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write,
                                               FileShare.None, Chunk, FileOptions.SequentialScan))
            {
                owned = true;
                token.ThrowIfCancellationRequested();
                progress("download", 0);
                transfer(output, progress, token);
                token.ThrowIfCancellationRequested();
                output.Flush(true);
            }
            progress("verify", EngineerBanks.PackBytes);
            using (OpenVerified(part, token)) { }
            token.ThrowIfCancellationRequested();
            CheckPath(path);
            if (File.Exists(path)) File.Replace(part, path, null);
            else File.Move(part, path);
            owned = false;
            return false;
        }
        finally
        {
            if (owned)
            {
                try { File.Delete(part); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static void CopyBounded(Stream input, Stream output, Action<string, long> progress, CancellationToken token)
    {
        byte[] block = new byte[Chunk];
        long count = 0;
        var clock = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int n = input.Read(block, 0, block.Length);
            if (n == 0) break;
            if (n > EngineerBanks.PackBytes - count)
                throw new InvalidDataException("Архив озвучки больше ожидаемого.");
            output.Write(block, 0, n);
            count += n;
            if (clock.ElapsedMilliseconds >= 100 || count == EngineerBanks.PackBytes)
            {
                progress("download", count);
                clock.Restart();
            }
        }
        token.ThrowIfCancellationRequested();
        if (count != EngineerBanks.PackBytes)
            throw new InvalidDataException("Загрузка прервалась. Архив получен не полностью.");
    }

    private static void Receive(Stream output, Action<string, long> progress, CancellationToken token)
    {
        // Never forward an exception from the HTTP stack: it can include the
        // ephemeral redirect query. Only status codes and our own text escape.
        try
        {
            if (ServicePointManager.SecurityProtocol != SecurityProtocolType.SystemDefault &&
                (ServicePointManager.SecurityProtocol & SecurityProtocolType.Tls12) == 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var current = new Uri(Source);
            for (int redirects = 0; redirects <= 4; redirects++)
            {
                token.ThrowIfCancellationRequested();
                if (!Allowed(current)) throw new InvalidDataException("Адрес загрузки отклонён.");
                var request = (HttpWebRequest)WebRequest.Create(current);
                request.AllowAutoRedirect = false;
                request.AutomaticDecompression = DecompressionMethods.None;
                request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                request.Timeout = 30000;
                request.ReadWriteTimeout = 30000;
                request.UserAgent = "F1-25-RU-Launcher/1.0";
                request.Accept = "application/octet-stream";
                request.UseDefaultCredentials = false;
                using (token.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int code = (int)response.StatusCode;
                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        Uri next;
                        string location = response.Headers[HttpResponseHeader.Location];
                        if (String.IsNullOrEmpty(location) || !Uri.TryCreate(current, location, out next) || !Allowed(next))
                            throw new InvalidDataException("GitHub перенаправил загрузку на недопустимый адрес.");
                        current = next;
                        continue;
                    }
                    if (code != 200) throw new InvalidDataException("GitHub: неожиданный ответ HTTP " + code + ".");
                    if (response.ContentLength >= 0 && response.ContentLength != EngineerBanks.PackBytes)
                        throw new InvalidDataException("Размер файла на GitHub не совпадает с версией пакета.");
                    using (Stream input = response.GetResponseStream())
                        CopyBounded(input, output, progress, token);
                    return;
                }
            }
            throw new InvalidDataException("Слишком много перенаправлений при загрузке с GitHub.");
        }
        catch (WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            int code = response == null ? 0 : (int)response.StatusCode;
            if (ex.Response != null) ex.Response.Close();
            token.ThrowIfCancellationRequested();
            if (code == 404)
                throw new IOException("Пакет озвучки пока недоступен на GitHub (HTTP 404). Повторите загрузку позже.");
            throw new IOException("Не удалось скачать озвучку с GitHub (" +
                (code > 0 ? "HTTP " + code : ex.Status.ToString()) + "). Проверьте подключение и повторите попытку.");
        }
        catch (InvalidDataException) { token.ThrowIfCancellationRequested(); throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("Загрузка прервана. Проверьте подключение и свободное место. Код: 0x" +
                                  ex.HResult.ToString("X8") + ".");
        }
    }
}
