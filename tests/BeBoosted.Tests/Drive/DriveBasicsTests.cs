using BeBoosted.Application.Drive;
using BeBoosted.Application.Settings;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Drive;

public sealed class DriveBasicsTests
{
    [Theory]
    [InlineData("https://drive.google.com/drive/folders/1TztDxLbDeEKwPFz0wxkh-op9WavGTore", "1TztDxLbDeEKwPFz0wxkh-op9WavGTore")]
    [InlineData("https://drive.google.com/drive/u/0/folders/1Tzt_x-9?usp=sharing", "1Tzt_x-9")]
    [InlineData("https://drive.google.com/open?id=1Tzt_x-9", "1Tzt_x-9")]
    [InlineData("  1TztDxLbDeEKwPFz0wxkh-op9WavGTore  ", "1TztDxLbDeEKwPFz0wxkh-op9WavGTore")]
    public void TryParse_AcceptedForms(string text, string id)
        => Assert.Equal(id, DriveFolderLink.TryParse(text));

    [Theory]
    [InlineData("https://docs.google.com/document/d/1uL6/edit")]
    [InlineData("https://example.com/folders/1Tzt")]
    [InlineData("")]
    [InlineData("not a link")]
    [InlineData("https://drive.google.com/drive/my-drive")]
    public void TryParse_Rejects(string text)
        => Assert.Null(DriveFolderLink.TryParse(text));

    [Fact]
    public void TryParse_NullIsRejected() => Assert.Null(DriveFolderLink.TryParse(null));

    [Theory]
    [InlineData(DriveTypes.Doc, "Google Doc")]
    [InlineData(DriveTypes.Sheet, "Google Sheet")]
    [InlineData(DriveTypes.Slides, "Google Slides")]
    [InlineData("application/pdf", "PDF")]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "Word document")]
    [InlineData(DriveTypes.Folder, "Folder")]
    [InlineData(DriveTypes.Shortcut, "Shortcut")]
    [InlineData("image/png", "File")]
    public void LabelFor(string mime, string label)
        => Assert.Equal(label, DriveTypes.LabelFor(mime));

    [Fact]
    public void ExportMimeFor_DocsAndSlidesAsPlainText_SheetsAsCsv_OthersNull()
    {
        Assert.Equal("text/plain", DriveTypes.ExportMimeFor(DriveTypes.Doc));
        Assert.Equal("text/plain", DriveTypes.ExportMimeFor(DriveTypes.Slides));
        Assert.Equal("text/csv", DriveTypes.ExportMimeFor(DriveTypes.Sheet));
        Assert.Null(DriveTypes.ExportMimeFor("application/pdf"));
        Assert.Null(DriveTypes.ExportMimeFor(DriveTypes.Folder));
    }

    [Fact]
    public void Cap_CutsAtTheLastLineBreakAtOrBeforeTheLimit()
    {
        var text = new string('a', 100) + "\n" + new string('b', DriveIndexText.MaxTextLength);
        Assert.Equal(new string('a', 100), DriveIndexText.Cap(text));
        Assert.Equal("short", DriveIndexText.Cap("short"));
    }

    [Fact]
    public void Cap_WithNoLineBreak_CutsHard()
    {
        var capped = DriveIndexText.Cap(new string('x', DriveIndexText.MaxTextLength + 50));
        Assert.Equal(DriveIndexText.MaxTextLength, capped.Length);
    }

    [Fact]
    public void Cap_WhenTheOnlyLineBreakIsTheFirstCharacter_CutsHard()
    {
        var capped = DriveIndexText.Cap("\n" + new string('x', DriveIndexText.MaxTextLength + 50));
        Assert.Equal(DriveIndexText.MaxTextLength, capped.Length);
    }

    [Fact]
    public void Build_JoinsTitlePathAndText_SkippingNulls()
    {
        Assert.Equal("T\nA/B\nbody", DriveIndexText.Build("T", "A/B", "body"));
        Assert.Equal("T\nbody", DriveIndexText.Build("T", null, "body"));
        Assert.Equal("T", DriveIndexText.Build("T", null, null));
    }

    [Fact]
    public void Connection_StoresCiphertextOnlyAndClearKeepsTheClient()
    {
        var store = new InMemorySettingsStore();
        var c = new DriveConnection(store);
        Assert.False(c.IsConnected);
        c.ClientId = "id";
        c.ProtectedClientSecret = "cipher-secret";
        c.ProtectedRefreshToken = "cipher-token";
        c.AccountEmail = "a@b.c";

        Assert.True(c.IsConnected);
        Assert.Equal("cipher-token", store.Get(SettingKeys.DriveRefreshToken));
        Assert.Equal("cipher-secret", store.Get(SettingKeys.DriveClientSecret));

        c.Clear(signInExpired: false);
        Assert.False(c.IsConnected);
        Assert.Null(c.AccountEmail);
        Assert.Equal("id", c.ClientId);
        Assert.Equal("cipher-secret", c.ProtectedClientSecret);
        Assert.False(c.SignInExpired);

        c.ProtectedClientSecret = "";
        Assert.Null(c.ProtectedClientSecret);
    }

    [Fact]
    public void Connection_ClearMarksExpiry_AndSettingATokenClearsTheMark()
    {
        var store = new InMemorySettingsStore();
        var c = new DriveConnection(store);
        c.ProtectedRefreshToken = "t";
        c.Clear(signInExpired: true);
        Assert.True(c.SignInExpired);
        Assert.Equal("true", store.Get(SettingKeys.DriveSignInExpired));
        Assert.False(c.IsConnected);

        c.ProtectedRefreshToken = "t2";
        Assert.False(c.SignInExpired);
        Assert.Null(store.Get(SettingKeys.DriveSignInExpired));
    }
}
