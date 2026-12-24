// Weather from open-meteo.com, shared by the quick panel and the weather widgets. Only the city
// name is sent. Answers are kept for 15 minutes, failures for 2, so that nothing is asked often.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;

namespace NeatWindows
{
    class WeatherDay
    {
        public DateTime Date;
        public int Code;
        public double Low, High;
    }

    class WeatherData
    {
        public string Place, Error;               // Error is null if the rest is filled in
        public double Temperature, Feels, Wind;   // Celsius and km/h
        public int Code;
        public List<WeatherDay> Days = new List<WeatherDay>();
        public DateTime At;

        public static string Sky(int code)
        {
            return code == 0 ? "Clear" : code <= 3 ? "Cloudy" : code <= 48 ? "Fog" : code <= 67 ? "Rain"
                : code <= 77 ? "Snow" : code <= 82 ? "Showers" : code <= 86 ? "Snow showers" : "Thunder";
        }

        // A picture from the Segoe UI Symbol font.
        public static string Glyph(int code)
        {
            return code == 0 ? "\u2600" : code <= 2 ? "\u26C5" : code <= 48 ? "\u2601" : code <= 67 ? "\u2614"
                : code <= 77 ? "\u2744" : code <= 82 ? "\u2614" : code <= 86 ? "\u2744" : "\u26A1";
        }
    }

    // All calls, and all callbacks, are on the window thread.
    static class Weather
    {
        static readonly Dictionary<string, WeatherData> known = new Dictionary<string, WeatherData>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, List<Action<WeatherData>>> waiting = new Dictionary<string, List<Action<WeatherData>>>(StringComparer.OrdinalIgnoreCase);

        // Calls done at once if the answer is at hand, or else when it arrives.
        public static void Get(string city, Action<WeatherData> done)
        {
            WeatherData data;
            if (known.TryGetValue(city, out data) && DateTime.UtcNow - data.At < TimeSpan.FromMinutes(data.Error == null ? 15 : 2))
            {
                done(data);
                return;
            }
            List<Action<WeatherData>> list;
            if (waiting.TryGetValue(city, out list))
            {
                list.Add(done);
                return;
            }
            waiting[city] = list = new List<Action<WeatherData>> { done };
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                WeatherData got;
                try { got = Fetch(city); }
                catch (Exception ex) { got = new WeatherData { Error = "Not available: " + ex.Message }; }
                got.At = DateTime.UtcNow;
                ui.BeginInvoke(new Action(() =>
                {
                    known[city] = got;
                    waiting.Remove(city);
                    foreach (Action<WeatherData> a in list) a(got);
                }));
            });
        }

        static WeatherData Fetch(string city)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            var places = Read("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city));
            object found;
            if (!places.TryGetValue("results", out found)) return new WeatherData { Error = "No place called " + city + "." };
            var place = (Dictionary<string, object>)((IList)found)[0];
            var all = Read(string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&timezone=auto&forecast_days=6"
                + "&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min",
                place["latitude"], place["longitude"]));
            var now = (Dictionary<string, object>)all["current"];
            var data = new WeatherData
            {
                Place = (string)place["name"],
                Temperature = Number(now["temperature_2m"]), Feels = Number(now["apparent_temperature"]),
                Wind = Number(now["wind_speed_10m"]), Code = (int)Number(now["weather_code"])
            };
            var daily = (Dictionary<string, object>)all["daily"];
            var dates = (IList)daily["time"];
            for (int i = 0; i < dates.Count; i++)
                data.Days.Add(new WeatherDay
                {
                    Date = DateTime.ParseExact((string)dates[i], "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Code = (int)Number(((IList)daily["weather_code"])[i]),
                    High = Number(((IList)daily["temperature_2m_max"])[i]),
                    Low = Number(((IList)daily["temperature_2m_min"])[i])
                });
            return data;
        }

        static double Number(object o) { return Convert.ToDouble(o, CultureInfo.InvariantCulture); }

        static Dictionary<string, object> Read(string url)
        {
            using (var web = new WebClient { Encoding = Encoding.UTF8 })
                return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(web.DownloadString(url));
        }
    }
}
