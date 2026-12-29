// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Environment = System.Environment;

namespace Lumora.Core.Logging
{
    public static class Logger
    {
        private const int KeepLogFiles = 10;

        private static string? _logFile;
        private static bool _fileResolved;
        private static readonly object _fileLock = new();
        private static readonly object _flushLock = new();
        private static readonly DateTime _started = DateTime.UtcNow;
        private static readonly ConcurrentQueue<string> _logQueue = new();
        private static readonly AutoResetEvent _logEvent = new(false);
        private static readonly CancellationTokenSource _cancellationTokenSource = new();
        public delegate void GameEngineLogProxy(LogLevel level, String messages);
        public static event GameEngineLogProxy? LogToGameEngine;
        static Logger()
        {
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            Task.Run(() => ProcessLogQueue(_cancellationTokenSource.Token));
        }

        // an uncaught throw ends the process when this returns, before the flush thread's next pass
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var thread = Thread.CurrentThread;
            string name = string.IsNullOrEmpty(thread.Name) ? thread.ManagedThreadId.ToString() : thread.Name;
            _logQueue.Enqueue($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{LogLevel.ERROR}] FATAL: unhandled exception on thread '{name}': {e.ExceptionObject}");
            FlushLogQueue(waitForWriter: true);
        }

        public static event Action<LogLevel, string, string> OnLogWritten = null!;

        // this session's file in the data folder. resolved on the first flush, not the static ctor
        // so the folder the bootstrap pins wins even when something logs before the bootstrap ran -xlinka
        public static string LogFile
        {
            get { lock (_fileLock) { ResolveFile(); return _logFile ?? string.Empty; } }
        }
        public static string LogDirectory => Persistence.PathResolver.LogsPath;

        // on only while diagnosing, debug calls are a firehose and choke the console/file
        // call sites read it to skip building expensive diagnostic strings, keep it a plain bool -xlinka
        public static bool EnableDebug
        {
            get => MinimumLevel == LogLevel.DEBUG;
            set => MinimumLevel = value ? LogLevel.DEBUG : LogLevel.LOG;
        }

        // LUMORA_LOG_LEVEL, DEBUG/LOG/WARN/ERROR, moves the floor without a rebuild. default LOG -xlinka
        public static LogLevel MinimumLevel { get; set; } = ReadLevelFromEnvironment();

        // enum is ordered by age not severity, DEBUG came last, rank explicitly, never compare the raw values
        private static int Severity(LogLevel level) => level switch
        {
            LogLevel.DEBUG => 0,
            LogLevel.LOG => 1,
            LogLevel.WARN => 2,
            LogLevel.ERROR => 3,
            _ => 1,
        };

        private static LogLevel ReadLevelFromEnvironment()
        {
            var raw = Environment.GetEnvironmentVariable("LUMORA_LOG_LEVEL");
            return raw?.Trim().ToUpperInvariant() switch
            {
                "DEBUG" => LogLevel.DEBUG,
                "LOG" or "INFO" => LogLevel.LOG,
                "WARN" or "WARNING" => LogLevel.WARN,
                "ERROR" => LogLevel.ERROR,
                _ => LogLevel.LOG,
            };
        }

        // REPEAT SUPPRESSION
        // same exact text over RepeatThreshold inside RepeatWindow is dropped until the window lapses, then one
        // summary -xlinka
        private const int RepeatThreshold = 5;
        private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(10);
        private const int RepeatTableCap = 512;
        private sealed class RepeatEntry
        {
            public DateTime WindowStart;
            public int Count;
            public int Dropped;
            public LogLevel Level;
        }
        private static readonly Dictionary<string, RepeatEntry> _repeats = new();
        private static readonly object _repeatLock = new();

        private static void WriteLog(LogLevel level, string message)
        {
            if (Severity(level) < Severity(MinimumLevel)) return;
            DateTime now = DateTime.Now;
            string? summary = null;
            lock (_repeatLock)
            {
                if (_repeats.TryGetValue(message, out var entry))
                {
                    if (now - entry.WindowStart > RepeatWindow)
                    {
                        if (entry.Dropped > 0)
                            summary = Summary(message, entry, now);
                        entry.WindowStart = now;
                        entry.Count = 1;
                        entry.Dropped = 0;
                        entry.Level = level;
                    }
                    else
                    {
                        entry.Count++;
                        if (entry.Count > RepeatThreshold)
                        {
                            entry.Dropped++;
                            return;
                        }
                    }
                }
                else
                {
                    if (_repeats.Count >= RepeatTableCap)
                        PruneRepeats(now);
                    _repeats[message] = new RepeatEntry { WindowStart = now, Count = 1, Level = level };
                }
            }
            if (summary != null)
                Emit(level, now, summary);
            Emit(level, now, message);
        }

        private static string Summary(string message, RepeatEntry entry, DateTime now)
            => $"{message} (repeated {entry.Dropped} more times in the last {(now - entry.WindowStart).TotalSeconds:F0}s, dropped)";

        // runs on the flush thread
        private static void SweepRepeats()
        {
            DateTime now = DateTime.Now;
            List<(LogLevel level, string text)>? due = null;
            lock (_repeatLock)
            {
                List<string>? expired = null;
                foreach (var pair in _repeats)
                {
                    if (now - pair.Value.WindowStart <= RepeatWindow)
                        continue;
                    if (pair.Value.Dropped > 0)
                        (due ??= new()).Add((pair.Value.Level, Summary(pair.Key, pair.Value, now)));
                    (expired ??= new()).Add(pair.Key);
                }
                if (expired != null)
                    foreach (var key in expired)
                        _repeats.Remove(key);
            }
            if (due == null)
                return;
            foreach (var (level, text) in due)
                Emit(level, now, text);
        }

        private static void PruneRepeats(DateTime now)
        {
            List<string>? expired = null;
            foreach (var pair in _repeats)
            {
                if (now - pair.Value.WindowStart > RepeatWindow)
                    (expired ??= new()).Add(pair.Key);
            }
            if (expired != null)
                foreach (var key in expired)
                    _repeats.Remove(key);
            if (_repeats.Count >= RepeatTableCap)
                _repeats.Clear();
        }

        // console prints on the loggers thread, a print flushes stdout every line in a debug build
        // warn and error print on the callers thread after the queue, order holds, the line before a crash isnt stuck.
        // with the logger thread mid batch they join its queue instead -xlinka
        private static readonly ConcurrentQueue<(LogLevel Level, string Message)> _engineQueue = new();
        private static readonly object _engineLock = new();

        private static void Emit(LogLevel level, DateTime now, string message)
        {
            // object and user names end up in here, so indent line breaks or a name can fake a log entry of its own - xlinka
            message = message.ReplaceLineEndings("\n    ");
            string timestamp = now.ToString("yyyy-MM-dd HH:mm:ss");
            string logEntry = $"[{timestamp}] [{level}] {message}";
            _logQueue.Enqueue(logEntry);

            if (level == LogLevel.WARN || level == LogLevel.ERROR)
            {
                // the logger thread holds the lock while it prints its batch and a warning from the world thread sat
                // that out, 0.4 s inside a script node when a refused write warned as an avatar arrived. busy = this
                // line joins the queue it is draining and prints straight after the ones before it -xlinka
                if (Monitor.TryEnter(_engineLock))
                {
                    try
                    {
                        DrainEngineQueue();
                        if (LogToGameEngine is { } engine)
                            engine(level, message);
                        else
                            Console.WriteLine(logEntry);
                    }
                    finally
                    {
                        Monitor.Exit(_engineLock);
                    }
                }
                else
                {
                    _engineQueue.Enqueue((level, message));
                }
            }
            else
            {
                _engineQueue.Enqueue((level, message));
            }
            _logEvent.Set();
            OnLogWritten?.Invoke(level, timestamp, message);
        }

        // caller holds _engineLock
        private static void DrainEngineQueue()
        {
            var engine = LogToGameEngine;
            while (_engineQueue.TryDequeue(out var line))
                engine?.Invoke(line.Level, line.Message);
        }

        // prints what's still queued for the engine console, on the calling thread
        public static void FlushToGameEngine()
        {
            lock (_engineLock)
                DrainEngineQueue();
        }

        private static void ProcessLogQueue(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    _logEvent.WaitOne(TimeSpan.FromSeconds(10));
                    // The engine console can block while a native driver is starting.
                    if (Persistence.PathResolver.IsInitialized || DateTime.UtcNow - _started >= TimeSpan.FromSeconds(3))
                        FlushLogQueue();
                    FlushToGameEngine();
                    SweepRepeats();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Logger encountered an error: {ex.Message}");
                }
            }
        }

        // straight to the file, for lines a server already showed on its own console - xlinka
        public static void FileOnly(LogLevel level, string message)
        {
            if (!WriteFile)
                return;
            _logQueue.Enqueue($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message.ReplaceLineEndings("\n    ")}");
            _logEvent.Set();
        }

        public static void StartupCheckpoint(string message)
        {
            Log(message);
            FlushLogQueue(waitForWriter: true);
        }

        // off = no lumora_*.log at all, for a service whose output is kept by whatever runs it
        public static bool WriteFile { get; set; } = true;

        // null = the data folder's logs, set before the first line is written or it lands in the default
        public static string? LogFolder { get; set; }

        private static void FlushLogQueue(bool waitForWriter = false)
        {
            if (!WriteFile)
            {
                while (_logQueue.TryDequeue(out _)) { }
                return;
            }
            if (!waitForWriter && _logQueue.IsEmpty) return;
            string? file;
            lock (_fileLock)
            {
                ResolveFile();
                file = _logFile;
            }
            if (string.IsNullOrWhiteSpace(file))
            {
                while (_logQueue.TryDequeue(out _)) { }
                return;
            }

            try
            {
                lock (_flushLock)
                {
                    // A concurrent writer can empty the queue before disposing its buffer.
                    if (_logQueue.IsEmpty) return;
                    using var writer = new StreamWriter(file, append: true);
                    while (_logQueue.TryDequeue(out var logEntry))
                    {
                        writer.WriteLine(logEntry);
                    }
                }
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"Failed to write logs to file: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine($"Failed to write logs to file: {ex.Message}");
            }
        }

        private static void ResolveFile()
        {
            if (_fileResolved)
                return;
            _fileResolved = true;
            foreach (var directory in CandidateDirectories())
            {
                if (string.IsNullOrWhiteSpace(directory))
                    continue;
                try
                {
                    Directory.CreateDirectory(directory);
                    _logFile = Path.Combine(directory, $"lumora_{DateTime.Now:yyyy-MM-dd_HH-mm-ss_fff}.log");
                    using (File.Open(_logFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
                    PruneOldLogs(directory);
                    string current = _logFile;
                    Task.Run(() => PreviousRun.Report(directory, current));
                    return;
                }
                catch
                {
                    // next candidate, logging must never block startup
                }
            }
            _logFile = null;
        }

        private static IEnumerable<string> CandidateDirectories()
        {
            if (!string.IsNullOrWhiteSpace(LogFolder))
                yield return LogFolder!;
            yield return Persistence.PathResolver.LogsPath;
            yield return Path.Combine(Path.GetTempPath(), Persistence.PathResolver.FolderName, "logs");
        }

        private static void PruneOldLogs(string directory)
        {
            try
            {
                var files = Directory.GetFiles(directory, "lumora_*.log");
                if (files.Length <= KeepLogFiles)
                    return;
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - KeepLogFiles; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }

        public static void Shutdown()
        {
            _cancellationTokenSource.Cancel();
            SweepRepeats();
            Emit(LogLevel.LOG, DateTime.Now, PreviousRun.CleanExitLine);
            FlushLogQueue(waitForWriter: true);
        }

        // the clean shutdown mark, written now and on disk before this returns. for a stop the process may not outlive,
        // the shutdown that follows still writes its own - xlinka
        public static void MarkCleanExit()
        {
            SweepRepeats();
            Emit(LogLevel.LOG, DateTime.Now, PreviousRun.CleanExitLine);
            FlushLogQueue(waitForWriter: true);
        }

        public static void Log(string message)
        {
            WriteLog(LogLevel.LOG, message);
        }

        private const int OnceTableCap = 4096;
        private static readonly HashSet<string> _once = new();

        // one line per key per run, for things that repeat per copy. debug runs still log every one
        public static void LogOnce(string key, string message)
        {
            lock (_once)
            {
                if (_once.Count >= OnceTableCap)
                    _once.Clear();
                if (!_once.Add(key))
                {
                    Debug(message);
                    return;
                }
            }
            Log(message);
        }
        public static void Warn(string message)
        {
            WriteLog(LogLevel.WARN, message);
        }
        public static void Error(string message)
        {
            WriteLog(LogLevel.ERROR, message);
        }
        public static void Debug(string message)
        {
            WriteLog(LogLevel.DEBUG, message);
        }

        public static void Debug(ref DebugMessage message)
        {
            if (message.Enabled)
                WriteLog(LogLevel.DEBUG, message.Text());
        }

        [InterpolatedStringHandler]
        public ref struct DebugMessage
        {
            private DefaultInterpolatedStringHandler _text;
            public readonly bool Enabled;

            public DebugMessage(int literalLength, int formattedCount, out bool isEnabled)
            {
                Enabled = isEnabled = MinimumLevel == LogLevel.DEBUG;
                _text = isEnabled ? new DefaultInterpolatedStringHandler(literalLength, formattedCount) : default;
            }

            public void AppendLiteral(string value) => _text.AppendLiteral(value);
            public void AppendFormatted<T>(T value) => _text.AppendFormatted(value);
            public void AppendFormatted<T>(T value, string? format) => _text.AppendFormatted(value, format);
            public void AppendFormatted<T>(T value, int alignment) => _text.AppendFormatted(value, alignment);
            public void AppendFormatted<T>(T value, int alignment, string? format) => _text.AppendFormatted(value, alignment, format);
            public void AppendFormatted(ReadOnlySpan<char> value) => _text.AppendFormatted(value);
            public void AppendFormatted(string? value) => _text.AppendFormatted(value);
            public void AppendFormatted(object? value, int alignment = 0, string? format = null) => _text.AppendFormatted(value, alignment, format);

            internal string Text() => _text.ToStringAndClear();
        }

        public enum LogLevel
        {
            LOG,
            WARN,
            ERROR,
            DEBUG
        }
    }
}
