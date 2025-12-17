using System;
using System.Collections.Generic;
using System.Threading;

namespace ExamTicket13_Full
{
    
    public interface IConfigurationSource
    {
        string Name { get; }
        Dictionary<string, string> Load();
        void Save(Dictionary<string, string> data);
    }

    
    public class FileConfigurationSource : IConfigurationSource
    {
        public string Name => "File";

        public Dictionary<string, string> Load()
        {
            return new Dictionary<string, string>
            {
                { "AppName", "SuperApp" },
                { "LogLevel", "Info" }
            };
        }

        public void Save(Dictionary<string, string> data)
        {
            
        }
    }

    
    public class EnvironmentConfigurationSource : IConfigurationSource
    {
        public string Name => "Environment";

        public Dictionary<string, string> Load()
        {
            return new Dictionary<string, string>
            {
                { "LogLevel", "Warning" },   
                { "Region", "KZ" }
            };
        }

        public void Save(Dictionary<string, string> data)
        {
            
        }
    }

    
    public class AuditRecord
    {
        public DateTime TimestampUtc { get; init; }
        public string Key { get; init; }
        public string OldValue { get; init; }
        public string NewValue { get; init; }
        public string Source { get; init; }
    }

    // Singleton: ConfigurationManager
    public sealed class ConfigurationManager
    {
        private static ConfigurationManager _instance;
        private static readonly object _instanceLock = new object();

        private readonly ReaderWriterLockSlim _rw = new ReaderWriterLockSlim();
        private readonly object _initLock = new object();

        private bool _initialized;
        private List<IConfigurationSource> _sources = new List<IConfigurationSource>();
        private Dictionary<string, string> _config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<AuditRecord> _audit = new List<AuditRecord>();

        
        public event Action<string, string, string> ConfigurationChanged;

        private ConfigurationManager() { }

        public static ConfigurationManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    lock (_instanceLock)
                    {
                        if (_instance == null)
                            _instance = new ConfigurationManager();
                    }
                }
                return _instance;
            }
        }

        
        public void Initialize(params IConfigurationSource[] sources)
        {
            if (_initialized) return;

            lock (_initLock)
            {
                if (_initialized) return;

                if (sources == null || sources.Length == 0)
                    throw new ArgumentException("Нужно передать хотя бы один источник конфигурации.");

                _sources = new List<IConfigurationSource>(sources);

                
                _rw.EnterWriteLock();
                try
                {
                    var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                   
                    foreach (var src in _sources)
                    {
                        var data = src.Load() ?? new Dictionary<string, string>();
                        foreach (var kv in data)
                            merged[kv.Key] = kv.Value;
                    }

                    _config = merged;
                    _initialized = true;
                }
                finally
                {
                    _rw.ExitWriteLock();
                }
            }
        }

        public string GetValue(string key)
        {
            EnsureInitialized();

            _rw.EnterReadLock();
            try
            {
                return _config.TryGetValue(key, out var value) ? value : null;
            }
            finally
            {
                _rw.ExitReadLock();
            }
        }

        
        public void SetValue(string key, string value, string changeSource = "Manual")
        {
            EnsureInitialized();

            Validate(key, value);

            _rw.EnterWriteLock();
            try
            {
                _config.TryGetValue(key, out var oldValue);

                
                if (string.Equals(oldValue, value, StringComparison.Ordinal))
                    return;

                _config[key] = value;

                _audit.Add(new AuditRecord
                {
                    TimestampUtc = DateTime.UtcNow,
                    Key = key,
                    OldValue = oldValue,
                    NewValue = value,
                    Source = changeSource
                });
            }
            finally
            {
                _rw.ExitWriteLock();
            }

            
            ConfigurationChanged?.Invoke(key, value, changeSource);
        }

       
        public void Persist(Func<IConfigurationSource, bool> filter = null)
        {
            EnsureInitialized();

            Dictionary<string, string> snapshot;

            _rw.EnterReadLock();
            try
            {
                
                snapshot = new Dictionary<string, string>(_config, StringComparer.OrdinalIgnoreCase);
            }
            finally
            {
                _rw.ExitReadLock();
            }

            foreach (var src in _sources)
            {
                if (filter != null && !filter(src))
                    continue;

                src.Save(snapshot);
            }
        }

        
        public IReadOnlyList<AuditRecord> GetAudit()
        {
            EnsureInitialized();

            _rw.EnterReadLock();
            try
            {
                return _audit.AsReadOnly();
            }
            finally
            {
                _rw.ExitReadLock();
            }
        }

        private void EnsureInitialized()
        {
            if (!_initialized)
                throw new InvalidOperationException("ConfigurationManager не инициализирован. Вызови Initialize() один раз при старте.");
        }

       
        private static void Validate(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Key не может быть пустым.");

            
            if (key.Equals("AppName", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("AppName не может быть пустым.");
        }
    }

    
    internal class Program
    {
        static void Main()
        {
            
            ConfigurationManager.Instance.Initialize(
                new FileConfigurationSource(),
                new EnvironmentConfigurationSource()
            );

            ConfigurationManager.Instance.ConfigurationChanged += (key, val, src) =>
            {
                Console.WriteLine($"[Changed] {key}={val} (source={src})");
            };

            Console.WriteLine(ConfigurationManager.Instance.GetValue("AppName"));   
            Console.WriteLine(ConfigurationManager.Instance.GetValue("LogLevel"));  

            ConfigurationManager.Instance.SetValue("LogLevel", "Error", "AdminPanel");
            ConfigurationManager.Instance.Persist(); 

            var audit = ConfigurationManager.Instance.GetAudit();
            Console.WriteLine($"Audit records: {audit.Count}");
        }
    }
}

