using PCControlCenter.Core;
using PCControlCenter.Data;
using Xunit;

namespace PCControlCenter.Tests
{
    public class SmokeTests
    {
        [Fact] public void BytesFormat() { Assert.Contains("1", Fmt.Bytes(1024 * 1024)); }
        [Fact] public void DatabaseInitAndSettingsRoundTrip()
        {
            Db.Init(); Db.SetSetting("test.key", "abc"); Assert.Equal("abc", Db.GetSetting("test.key", "x"));
            Db.AddHistory("Test", "hello"); Assert.NotEmpty(Db.History(5));
        }
    }
}
