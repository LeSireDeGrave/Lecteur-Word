using System.Globalization;
using System.Text;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace LecteurWord.Platform;

internal static class DocumentClipboard
{
    static readonly DataFormat<byte[]> WindowsHtml=DataFormat.CreateBytesPlatformFormat("HTML Format");
    static readonly DataFormat<byte[]> LinuxHtml=DataFormat.CreateBytesPlatformFormat("text/html");

    internal static async Task WriteAsync(IClipboard clipboard,CopyPayload payload,bool plainOnly)
    {
        if(plainOnly||payload.Html.Length==0)
        {
            await clipboard.SetTextAsync(payload.Text);
            return;
        }

        var item=DataTransferItem.CreateText(payload.Text);
        if(OperatingSystem.IsWindows())item.Set(WindowsHtml,WindowsFragment(payload.Html));
        else item.Set(LinuxHtml,Encoding.UTF8.GetBytes(payload.Html));
        var data=new DataTransfer();
        data.Add(item);
        try { await clipboard.SetDataAsync(data); }
        catch(NotSupportedException) { await clipboard.SetTextAsync(payload.Text); }
    }

    internal static byte[] WindowsFragment(string fragment)
    {
        const string prefix="<html><body><!--StartFragment-->",suffix="<!--EndFragment--></body></html>";
        const string format="Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        int start=string.Format(CultureInfo.InvariantCulture,format,0,0,0,0).Length;
        int fragmentStart=start+prefix.Length;
        int fragmentEnd=fragmentStart+Encoding.UTF8.GetByteCount(fragment);
        string header=string.Format(CultureInfo.InvariantCulture,format,start,fragmentEnd+suffix.Length,fragmentStart,fragmentEnd);
        return Encoding.UTF8.GetBytes(header+prefix+fragment+suffix);
    }
}
