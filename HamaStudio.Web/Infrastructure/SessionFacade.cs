using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace HamaStudio.Infrastructure
{
    /// <summary>
    /// Lớp bao (facade) giúp code cũ dạng <c>Session["Key"]</c> của ASP.NET MVC 5 chạy nguyên vẹn trên ASP.NET Core.
    /// - Chế độ Web: đọc/ghi vào <see cref="ISession"/> (cookie phiên) – serialize JSON kèm kiểu dữ liệu.
    /// - Chế độ API (JWT): dùng bộ nhớ theo từng người dùng (không có cookie).
    /// </summary>
    public class SessionFacade
    {
        private class Envelope
        {
            public string T { get; set; }
            public string V { get; set; }
        }

        private readonly ISession _session;
        private readonly IDictionary<string, object> _memory;

        public SessionFacade(ISession session)
        {
            _session = session;
        }

        public SessionFacade(IDictionary<string, object> memory)
        {
            _memory = memory;
        }

        public object this[string key]
        {
            get
            {
                if (_memory != null)
                {
                    lock (_memory) { return _memory.TryGetValue(key, out var v) ? v : null; }
                }

                if (_session == null) return null;
                string raw = _session.GetString(key);
                if (string.IsNullOrEmpty(raw)) return null;

                try
                {
                    var env = JsonConvert.DeserializeObject<Envelope>(raw);
                    if (env == null || string.IsNullOrEmpty(env.T)) return null;
                    var type = Type.GetType(env.T, throwOnError: false);
                    if (type == null) return null;
                    return JsonConvert.DeserializeObject(env.V, type);
                }
                catch
                {
                    return null;
                }
            }
            set
            {
                if (_memory != null)
                {
                    lock (_memory)
                    {
                        if (value == null) _memory.Remove(key); else _memory[key] = value;
                    }
                    return;
                }

                if (_session == null) return;
                if (value == null)
                {
                    _session.Remove(key);
                    return;
                }

                var env = new Envelope
                {
                    T = value.GetType().AssemblyQualifiedName,
                    V = JsonConvert.SerializeObject(value)
                };
                _session.SetString(key, JsonConvert.SerializeObject(env));
            }
        }

        public void Remove(string key)
        {
            if (_memory != null) { lock (_memory) { _memory.Remove(key); } return; }
            _session?.Remove(key);
        }

        public void Clear()
        {
            if (_memory != null) { lock (_memory) { _memory.Clear(); } return; }
            _session?.Clear();
        }
    }
}
