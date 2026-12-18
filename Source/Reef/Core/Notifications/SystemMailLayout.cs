namespace Reef.Core.Notifications;

/// <summary>Layout for mails Reef sends itself, output is a Scriban template</summary>
public static class SystemMailLayout
{
    public const string Ok = "#0F766E";
    public const string Warn = "#B45309";
    public const string Err = "#B42318";
    public const string Neutral = "#5A6680";

    private const string Font = "font-family:Inter,-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;";
    private const string Mono = "font-family:'Geist Mono',ui-monospace,SFMono-Regular,Consolas,'Liberation Mono',monospace;";
    private const string Ink = "#14213D";
    private const string Soft = "#3B4660";
    private const string Line = "#DCE0E7";

    public static string Build(string preheader, string status, string statusColor, string title, string intro, string body = "", string note = "", bool settingsFooter = true)
    {
        var noteRow = note.Length == 0 ? "" : $$$"""
          <tr><td style="padding-top:24px;{{{Font}}}font-size:16px;line-height:24px;color:{{{Soft}}};">{{{note}}}</td></tr>
""";
        var settingsLine = settingsFooter
            ? "This is an automated message from Reef. Choose which events send mail under Admin, Notifications."
            : "This is an automated message from Reef.";

        return $$$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width,initial-scale=1">
  <meta name="x-apple-disable-message-reformatting">
  <title>{{{title}}}</title>
  <style>
    @media (max-width: 620px) {
      .container { width: 100% !important; }
      .gutter { padding-left: 18px !important; padding-right: 18px !important; }
      .title { font-size: 26px !important; line-height: 32px !important; }
      .intro { font-size: 16px !important; line-height: 24px !important; }
    }
  </style>
</head>
<body style="margin:0;padding:0;background:#ffffff;-webkit-text-size-adjust:100%;-ms-text-size-adjust:100%;">
  <div style="display:none;font-size:1px;line-height:1px;max-height:0;max-width:0;opacity:0;overflow:hidden;mso-hide:all;">{{{preheader}}}</div>
  <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#ffffff" style="background:#ffffff;">
    <tr>
      <td align="center" class="gutter" style="padding:0 24px;">
        <table role="presentation" width="600" cellpadding="0" cellspacing="0" border="0" class="container" style="width:600px;max-width:600px;">
          <tr><td height="32" style="font-size:1px;line-height:32px;">&nbsp;</td></tr>
          <tr><td align="left" style="{{{Font}}}font-size:20px;line-height:24px;font-weight:700;letter-spacing:-0.01em;color:{{{Ok}}};">Reef</td></tr>
          <tr><td height="32" style="font-size:1px;line-height:32px;">&nbsp;</td></tr>
          <tr><td height="1" bgcolor="{{{Line}}}" style="background:{{{Line}}};font-size:1px;line-height:1px;">&nbsp;</td></tr>
          <tr><td height="32" style="font-size:1px;line-height:32px;">&nbsp;</td></tr>
          <tr><td style="padding-bottom:12px;{{{Font}}}font-size:14px;line-height:20px;font-weight:600;color:{{{statusColor}}};">{{{Mark(statusColor)}}}{{{status}}}</td></tr>
          <tr><td><h1 class="title" style="margin:0;{{{Font}}}font-size:32px;line-height:38px;font-weight:700;letter-spacing:-0.02em;color:{{{Ink}}};">{{{title}}}</h1></td></tr>
          <tr><td class="intro" style="padding-top:20px;{{{Font}}}font-size:18px;line-height:28px;color:{{{Soft}}};">{{{intro}}}</td></tr>
{{{body}}}{{{noteRow}}}
          {{~ if EnableCTA ~}}
          <tr>
            <td style="padding-top:32px;">
              <table role="presentation" cellpadding="0" cellspacing="0" border="0">
                <tr>
                  <td bgcolor="{{{Ok}}}" style="border-radius:4px;">
                    <a href="{{ CTAUrl }}" target="_blank" style="display:inline-block;padding:14px 24px;{{{Font}}}font-size:16px;line-height:20px;font-weight:600;color:#ffffff;text-decoration:none;border-radius:4px;">{{ CTAButtonText }}</a>
                  </td>
                </tr>
              </table>
            </td>
          </tr>
          {{~ end ~}}
          <tr><td height="48" style="font-size:1px;line-height:48px;">&nbsp;</td></tr>
          <tr>
            <td align="center" style="padding-bottom:32px;{{{Font}}}font-size:12px;line-height:18px;color:{{{Neutral}}};text-align:center;">
              {{~ if EnableCTA ~}}
              Button not working? Copy this link into your browser: <a href="{{ CTAUrl }}" target="_blank" style="color:{{{Ink}}};text-decoration:underline;word-break:break-all;">{{ CTAUrl }}</a><br><br>
              {{~ end ~}}
              {{{settingsLine}}}
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>
""";
    }

    private static string Mark(string color)
    {
        var shape = color switch
        {
            Err => "<path d=\"M2 2l6 6M8 2l-6 6\"/>",
            Warn => "<path d=\"M5 1.5 9 8.5H1Z\"/>",
            Neutral => $"<circle cx=\"5\" cy=\"5\" r=\"1.75\" fill=\"{color}\"/>",
            _ => "<circle cx=\"5\" cy=\"5\" r=\"3.5\"/>"
        };
        return $"<svg width=\"10\" height=\"10\" viewBox=\"0 0 10 10\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1.5\" stroke-linejoin=\"round\" aria-hidden=\"true\" style=\"display:inline-block;vertical-align:-1px;margin-right:6px;\">{shape}</svg>";
    }

    public static string Details(params (string Label, string Value, bool Numeric)[] rows)
    {
        var cells = string.Concat(rows.Select(r => $$$"""
                <tr>
                  <td width="35%" style="padding:14px 16px 14px 0;white-space:nowrap;border-top:1px solid {{{Line}}};{{{Font}}}font-size:14px;line-height:20px;color:{{{Neutral}}};">{{{r.Label}}}</td>
                  <td align="right" style="padding:14px 0;border-top:1px solid {{{Line}}};{{{(r.Numeric ? Mono : Font)}}}font-size:14px;line-height:20px;font-weight:500;color:{{{Ink}}};word-break:break-word;">{{{r.Value}}}</td>
                </tr>

"""));
        return $$$"""
          <tr>
            <td style="padding-top:32px;">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="border-bottom:1px solid {{{Line}}};">
{{{cells}}}              </table>
            </td>
          </tr>

""";
    }

    public static string Error(string value) => $$$"""
          <tr>
            <td style="padding-top:32px;">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                <tr><td style="padding:16px 18px;border-left:3px solid {{{Err}}};background:#FBF3F2;{{{Font}}}font-size:15px;line-height:22px;color:{{{Ink}}};white-space:pre-wrap;word-break:break-word;">{{{value}}}</td></tr>
              </table>
            </td>
          </tr>

""";

    public static string Code(string value) => $$$"""
          <tr>
            <td style="padding-top:32px;">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                <tr><td align="center" style="padding:24px;border:1px solid #CCD2DC;border-radius:4px;{{{Mono}}}font-size:36px;line-height:44px;font-weight:600;letter-spacing:10px;color:{{{Ink}}};">{{{value}}}</td></tr>
              </table>
            </td>
          </tr>

""";
}
