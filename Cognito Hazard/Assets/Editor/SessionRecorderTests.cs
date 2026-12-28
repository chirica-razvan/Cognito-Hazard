using System;
using System.Globalization;
using System.Threading;
using NUnit.Framework;

public class SessionRecorderTests
{
    [Test]
    public void ToCsvRow_FormatsValuesForPostgres()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo("ro-RO");
        try
        {
            var time = new DateTime(2026, 12, 28, 9, 5, 1, 20, DateTimeKind.Utc);
            Assert.AreEqual("0.5,,true,2026-12-28T09:05:01.020Z,\"{800,812}\",{}",
                SessionRecorder.ToCsvRow(0.5f, null, true, time, new[] { 800, 812 }, new int[0]));
        }
        finally { Thread.CurrentThread.CurrentCulture = culture; }
    }
}
