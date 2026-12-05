using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace CrystalUI
{
    internal class WeatherNow
    {
        public double Temp, Max, Min;
        public int Code;
    }

    // Open-Meteo: free, no key. It only ever gets the city the user typed and its coordinates.
    internal static class Weather
    {
        public static WeatherNow Last;
        public static event Action Updated;
        static DateTime fetchedAt;
        static bool busy;

        public static void Refresh(Dispatcher ui, bool force = false)
        {
            var c = App.Config;
            if (string.IsNullOrEmpty(c.WeatherPlace) || busy) return;
            if (!force && Last != null && (DateTime.Now - fetchedAt).TotalMinutes < 30) return;
            busy = true;
            double lat = c.WeatherLat, lon = c.WeatherLon;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                WeatherNow w = null;
                try
                {
                    var url = string.Format(CultureInfo.InvariantCulture,
                        "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,weather_code&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
                        lat, lon);
                    var j = Json(url);
                    var cur = (IDictionary)j["current"];
                    var day = (IDictionary)j["daily"];
                    w = new WeatherNow
                    {
                        Temp = Convert.ToDouble(cur["temperature_2m"]),
                        Code = Convert.ToInt32(cur["weather_code"]),
                        Max = Convert.ToDouble(((IList)day["temperature_2m_max"])[0]),
                        Min = Convert.ToDouble(((IList)day["temperature_2m_min"])[0]),
                    };
                }
                catch (Exception ex) { Log.Write("weather: " + ex.Message); }
                ui.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    if (w == null) return;
                    Last = w;
                    fetchedAt = DateTime.Now;
                    if (Updated != null) Updated();
                }));
            });
        }

        // City name -> place label and coordinates; null when nothing matches.
        public static void Find(string city, Dispatcher ui, Action<string, double, double> done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string place = null; double lat = 0, lon = 0;
                try
                {
                    var j = Json("https://geocoding-api.open-meteo.com/v1/search?count=1&format=json&language=" + (Lang.Pt ? "pt" : "en") + "&name=" + Uri.EscapeDataString(city.Trim()));
                    var list = j.ContainsKey("results") ? (IList)j["results"] : null;
                    if (list != null && list.Count > 0)
                    {
                        var r = (IDictionary)list[0];
                        place = Convert.ToString(r["name"]);
                        if (r.Contains("admin1")) place += ", " + r["admin1"];
                        lat = Convert.ToDouble(r["latitude"]);
                        lon = Convert.ToDouble(r["longitude"]);
                    }
                }
                catch (Exception ex) { Log.Write("weather search: " + ex.Message); }
                ui.BeginInvoke(new Action(() => done(place, lat, lon)));
            });
        }

        static Dictionary<string, object> Json(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new WebClient { Encoding = Encoding.UTF8 })
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "CrystalUI";
                return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(wc.DownloadString(url));
            }
        }

        public static void Forget()
        {
            Last = null;
            fetchedAt = DateTime.MinValue;
        }

        // WMO weather codes
        public static string Describe(int code)
        {
            if (code == 0) return Lang.T("Céu limpo", "Clear sky");
            if (code <= 2) return Lang.T("Poucas nuvens", "Partly cloudy");
            if (code == 3) return Lang.T("Nublado", "Overcast");
            if (code == 45 || code == 48) return Lang.T("Neblina", "Fog");
            if (code >= 51 && code <= 57) return Lang.T("Garoa", "Drizzle");
            if (code >= 61 && code <= 67) return Lang.T("Chuva", "Rain");
            if (code >= 71 && code <= 77) return Lang.T("Neve", "Snow");
            if (code >= 80 && code <= 82) return Lang.T("Pancadas de chuva", "Showers");
            if (code >= 85 && code <= 86) return Lang.T("Neve", "Snow");
            if (code >= 95) return Lang.T("Tempestade", "Thunderstorm");
            return "";
        }

        public static string Glyph(int code)
        {
            if (code == 0) return "";
            if (code <= 3) return "";
            if (code >= 95) return "";
            return "";
        }
    }
}
