namespace Hearth.UI.Components;

/// <summary>
/// Hearth's icons: clean, consistent outline icons on a 24×24 grid in <c>currentColor</c>. Each value is inner SVG
/// markup, so it works in <see cref="Icon"/> and anywhere MudBlazor takes an icon string.
/// </summary>
/// <remarks>
/// Drawn from Lucide (lucide-static 0.460.0), ISC License.
/// Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT). All other copyright
/// (c) for Lucide are held by Lucide Contributors 2022. Permission to use, copy, modify, and/or distribute this
/// software for any purpose with or without fee is hereby granted, provided that the above copyright notice and this
/// permission notice appear in all copies. THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES.
/// </remarks>
public static class LineIcons
{
    // A slightly lighter stroke than Lucide's default 2 reads crisper at Hearth's 16-20px sizes.
    private const string Stroke = @"<g fill=""none"" stroke=""currentColor"" stroke-width=""1.75"" stroke-linecap=""round"" stroke-linejoin=""round"">";
    private const string End = "</g>";

    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["message-circle"] = Stroke + @"<path d=""M7.9 20A9 9 0 1 0 4 16.1L2 22Z""/>" + End,
        ["bot"] = Stroke + @"<path d=""M12 8V4H8""/><rect width=""16"" height=""12"" x=""4"" y=""8"" rx=""2""/><path d=""M2 14h2""/><path d=""M20 14h2""/><path d=""M15 13v2""/><path d=""M9 13v2""/>" + End,
        ["inbox"] = Stroke + @"<polyline points=""22 12 16 12 14 15 10 15 8 12 2 12""/><path d=""M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z""/>" + End,
        ["library"] = Stroke + @"<path d=""m16 6 4 14""/><path d=""M12 6v14""/><path d=""M8 8v12""/><path d=""M4 4v16""/>" + End,
        ["settings"] = Stroke + @"<path d=""M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z""/><circle cx=""12"" cy=""12"" r=""3""/>" + End,
        ["terminal"] = Stroke + @"<polyline points=""4 17 10 11 4 5""/><line x1=""12"" x2=""20"" y1=""19"" y2=""19""/>" + End,
        ["layout-dashboard"] = Stroke + @"<rect width=""7"" height=""9"" x=""3"" y=""3"" rx=""1""/><rect width=""7"" height=""5"" x=""14"" y=""3"" rx=""1""/><rect width=""7"" height=""9"" x=""14"" y=""12"" rx=""1""/><rect width=""7"" height=""5"" x=""3"" y=""16"" rx=""1""/>" + End,
        ["user"] = Stroke + @"<path d=""M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2""/><circle cx=""12"" cy=""7"" r=""4""/>" + End,
        ["users"] = Stroke + @"<path d=""M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2""/><circle cx=""9"" cy=""7"" r=""4""/><path d=""M22 21v-2a4 4 0 0 0-3-3.87""/><path d=""M16 3.13a4 4 0 0 1 0 7.75""/>" + End,
        ["message-square-plus"] = Stroke + @"<path d=""M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z""/><path d=""M12 7v6""/><path d=""M9 10h6""/>" + End,
        ["send"] = Stroke + @"<path d=""M14.536 21.686a.5.5 0 0 0 .937-.024l6.5-19a.496.496 0 0 0-.635-.635l-19 6.5a.5.5 0 0 0-.024.937l7.93 3.18a2 2 0 0 1 1.112 1.11z""/><path d=""m21.854 2.147-10.94 10.939""/>" + End,
        ["arrow-up"] = Stroke + @"<path d=""m5 12 7-7 7 7""/><path d=""M12 19V5""/>" + End,
        ["square"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2""/>" + End,
        ["paperclip"] = Stroke + @"<path d=""m21.44 11.05-9.19 9.19a6 6 0 0 1-8.49-8.49l8.57-8.57A4 4 0 1 1 18 8.84l-8.59 8.57a2 2 0 0 1-2.83-2.83l8.49-8.48""/>" + End,
        ["mic"] = Stroke + @"<path d=""M12 2a3 3 0 0 0-3 3v7a3 3 0 0 0 6 0V5a3 3 0 0 0-3-3Z""/><path d=""M19 10v2a7 7 0 0 1-14 0v-2""/><line x1=""12"" x2=""12"" y1=""19"" y2=""22""/>" + End,
        ["copy"] = Stroke + @"<rect width=""14"" height=""14"" x=""8"" y=""8"" rx=""2"" ry=""2""/><path d=""M4 16c-1.1 0-2-.9-2-2V4c0-1.1.9-2 2-2h10c1.1 0 2 .9 2 2""/>" + End,
        ["thumbs-down"] = Stroke + @"<path d=""M17 14V2""/><path d=""M9 18.12 10 14H4.17a2 2 0 0 1-1.92-2.56l2.33-8A2 2 0 0 1 6.5 2H20a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-2.76a2 2 0 0 0-1.79 1.11L12 22a3.13 3.13 0 0 1-3-3.88Z""/>" + End,
        ["plus"] = Stroke + @"<path d=""M5 12h14""/><path d=""M12 5v14""/>" + End,
        ["x"] = Stroke + @"<path d=""M18 6 6 18""/><path d=""m6 6 12 12""/>" + End,
        ["check"] = Stroke + @"<path d=""M20 6 9 17l-5-5""/>" + End,
        ["search"] = Stroke + @"<circle cx=""11"" cy=""11"" r=""8""/><path d=""m21 21-4.3-4.3""/>" + End,
        ["trash-2"] = Stroke + @"<path d=""M3 6h18""/><path d=""M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6""/><path d=""M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2""/><line x1=""10"" x2=""10"" y1=""11"" y2=""17""/><line x1=""14"" x2=""14"" y1=""11"" y2=""17""/>" + End,
        ["pencil"] = Stroke + @"<path d=""M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z""/><path d=""m15 5 4 4""/>" + End,
        ["refresh-cw"] = Stroke + @"<path d=""M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8""/><path d=""M21 3v5h-5""/><path d=""M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16""/><path d=""M8 16H3v5""/>" + End,
        ["download"] = Stroke + @"<path d=""M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4""/><polyline points=""7 10 12 15 17 10""/><line x1=""12"" x2=""12"" y1=""15"" y2=""3""/>" + End,
        ["upload"] = Stroke + @"<path d=""M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4""/><polyline points=""17 8 12 3 7 8""/><line x1=""12"" x2=""12"" y1=""3"" y2=""15""/>" + End,
        ["ellipsis"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""1""/><circle cx=""19"" cy=""12"" r=""1""/><circle cx=""5"" cy=""12"" r=""1""/>" + End,
        ["chevron-right"] = Stroke + @"<path d=""m9 18 6-6-6-6""/>" + End,
        ["chevron-left"] = Stroke + @"<path d=""m15 18-6-6 6-6""/>" + End,
        ["chevron-down"] = Stroke + @"<path d=""m6 9 6 6 6-6""/>" + End,
        ["panel-left"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2""/><path d=""M9 3v18""/>" + End,
        ["panel-left-close"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2""/><path d=""M9 3v18""/><path d=""m16 15-3-3 3-3""/>" + End,
        ["panel-left-open"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2""/><path d=""M9 3v18""/><path d=""m14 9 3 3-3 3""/>" + End,
        ["bookmark"] = Stroke + @"<path d=""m19 21-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v16z""/>" + End,
        ["columns-2"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2""/><path d=""M12 3v18""/>" + End,
        ["message-square-dashed"] = Stroke + @"<path d=""M10 17H7l-4 4v-7""/><path d=""M14 17h1""/><path d=""M14 3h1""/><path d=""M19 3a2 2 0 0 1 2 2""/><path d=""M21 14v1a2 2 0 0 1-2 2""/><path d=""M21 9v1""/><path d=""M3 9v1""/><path d=""M5 3a2 2 0 0 0-2 2""/><path d=""M9 3h1""/>" + End,
        ["keyboard"] = Stroke + @"<rect width=""20"" height=""16"" x=""2"" y=""4"" rx=""2""/><path d=""M6 8h.01""/><path d=""M10 8h.01""/><path d=""M14 8h.01""/><path d=""M18 8h.01""/><path d=""M8 12h.01""/><path d=""M12 12h.01""/><path d=""M16 12h.01""/><path d=""M7 16h10""/>" + End,
        ["folder-plus"] = Stroke + @"<path d=""M12 10v6""/><path d=""M9 13h6""/><path d=""M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z""/>" + End,
        ["info"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><path d=""M12 16v-4""/><path d=""M12 8h.01""/>" + End,
        ["menu"] = Stroke + @"<line x1=""4"" x2=""20"" y1=""12"" y2=""12""/><line x1=""4"" x2=""20"" y1=""6"" y2=""6""/><line x1=""4"" x2=""20"" y1=""18"" y2=""18""/>" + End,
        ["external-link"] = Stroke + @"<path d=""M15 3h6v6""/><path d=""M10 14 21 3""/><path d=""M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6""/>" + End,
        ["link"] = Stroke + @"<path d=""M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71""/><path d=""M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71""/>" + End,
        ["pin"] = Stroke + @"<path d=""M12 17v5""/><path d=""M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1 2 2 0 0 0 0-4H8a2 2 0 0 0 0 4 1 1 0 0 1 1 1z""/>" + End,
        ["eye"] = Stroke + @"<path d=""M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0""/><circle cx=""12"" cy=""12"" r=""3""/>" + End,
        ["eye-off"] = Stroke + @"<path d=""M10.733 5.076a10.744 10.744 0 0 1 11.205 6.575 1 1 0 0 1 0 .696 10.747 10.747 0 0 1-1.444 2.49""/><path d=""M14.084 14.158a3 3 0 0 1-4.242-4.242""/><path d=""M17.479 17.499a10.75 10.75 0 0 1-15.417-5.151 1 1 0 0 1 0-.696 10.75 10.75 0 0 1 4.446-5.143""/><path d=""m2 2 20 20""/>" + End,
        ["circle"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/>" + End,
        ["circle-dot"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><circle cx=""12"" cy=""12"" r=""1""/>" + End,
        ["circle-alert"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><line x1=""12"" x2=""12"" y1=""8"" y2=""12""/><line x1=""12"" x2=""12.01"" y1=""16"" y2=""16""/>" + End,
        ["circle-x"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><path d=""m15 9-6 6""/><path d=""m9 9 6 6""/>" + End,
        ["bell"] = Stroke + @"<path d=""M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9""/><path d=""M10.3 21a1.94 1.94 0 0 0 3.4 0""/>" + End,
        ["bell-ring"] = Stroke + @"<path d=""M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9""/><path d=""M10.3 21a1.94 1.94 0 0 0 3.4 0""/><path d=""M4 2C2.8 3.7 2 5.7 2 8""/><path d=""M22 8c0-2.3-.8-4.3-2-6""/>" + End,
        ["clock"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><polyline points=""12 6 12 12 16 14""/>" + End,
        ["timer"] = Stroke + @"<line x1=""10"" x2=""14"" y1=""2"" y2=""2""/><line x1=""12"" x2=""15"" y1=""14"" y2=""11""/><circle cx=""12"" cy=""14"" r=""8""/>" + End,
        ["folder"] = Stroke + @"<path d=""M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z""/>" + End,
        ["folder-open"] = Stroke + @"<path d=""m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2""/>" + End,
        ["file-text"] = Stroke + @"<path d=""M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z""/><path d=""M14 2v4a2 2 0 0 0 2 2h4""/><path d=""M10 9H8""/><path d=""M16 13H8""/><path d=""M16 17H8""/>" + End,
        ["book-open"] = Stroke + @"<path d=""M12 7v14""/><path d=""M3 18a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h5a4 4 0 0 1 4 4 4 4 0 0 1 4-4h5a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1h-6a3 3 0 0 0-3 3 3 3 0 0 0-3-3z""/>" + End,
        ["sparkles"] = Stroke + @"<path d=""M9.937 15.5A2 2 0 0 0 8.5 14.063l-6.135-1.582a.5.5 0 0 1 0-.962L8.5 9.936A2 2 0 0 0 9.937 8.5l1.582-6.135a.5.5 0 0 1 .963 0L14.063 8.5A2 2 0 0 0 15.5 9.937l6.135 1.581a.5.5 0 0 1 0 .964L15.5 14.063a2 2 0 0 0-1.437 1.437l-1.582 6.135a.5.5 0 0 1-.963 0z""/><path d=""M20 3v4""/><path d=""M22 5h-4""/><path d=""M4 17v2""/><path d=""M5 18H3""/>" + End,
        ["zap"] = Stroke + @"<path d=""M4 14a1 1 0 0 1-.78-1.63l9.9-10.2a.5.5 0 0 1 .86.46l-1.92 6.02A1 1 0 0 0 13 10h7a1 1 0 0 1 .78 1.63l-9.9 10.2a.5.5 0 0 1-.86-.46l1.92-6.02A1 1 0 0 0 11 14z""/>" + End,
        ["lightbulb"] = Stroke + @"<path d=""M15 14c.2-1 .7-1.7 1.5-2.5 1-.9 1.5-2.2 1.5-3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5.7.7 1.3 1.5 1.5 2.5""/><path d=""M9 18h6""/><path d=""M10 22h4""/>" + End,
        ["heart-pulse"] = Stroke + @"<path d=""M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z""/><path d=""M3.22 12H9.5l.5-1 2 4.5 2-7 1.5 3.5h5.27""/>" + End,
        ["brain"] = Stroke + @"<path d=""M12 5a3 3 0 1 0-5.997.125 4 4 0 0 0-2.526 5.77 4 4 0 0 0 .556 6.588A4 4 0 1 0 12 18Z""/><path d=""M12 5a3 3 0 1 1 5.997.125 4 4 0 0 1 2.526 5.77 4 4 0 0 1-.556 6.588A4 4 0 1 1 12 18Z""/><path d=""M15 13a4.5 4.5 0 0 1-3-4 4.5 4.5 0 0 1-3 4""/><path d=""M17.599 6.5a3 3 0 0 0 .399-1.375""/><path d=""M6.003 5.125A3 3 0 0 0 6.401 6.5""/><path d=""M3.477 10.896a4 4 0 0 1 .585-.396""/><path d=""M19.938 10.5a4 4 0 0 1 .585.396""/><path d=""M6 18a4 4 0 0 1-1.967-.516""/><path d=""M19.967 17.484A4 4 0 0 1 18 18""/>" + End,
        ["shield"] = Stroke + @"<path d=""M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z""/>" + End,
        ["sliders-horizontal"] = Stroke + @"<line x1=""21"" x2=""14"" y1=""4"" y2=""4""/><line x1=""10"" x2=""3"" y1=""4"" y2=""4""/><line x1=""21"" x2=""12"" y1=""12"" y2=""12""/><line x1=""8"" x2=""3"" y1=""12"" y2=""12""/><line x1=""21"" x2=""16"" y1=""20"" y2=""20""/><line x1=""12"" x2=""3"" y1=""20"" y2=""20""/><line x1=""14"" x2=""14"" y1=""2"" y2=""6""/><line x1=""8"" x2=""8"" y1=""10"" y2=""14""/><line x1=""16"" x2=""16"" y1=""18"" y2=""22""/>" + End,
        ["server"] = Stroke + @"<rect width=""20"" height=""8"" x=""2"" y=""2"" rx=""2"" ry=""2""/><rect width=""20"" height=""8"" x=""2"" y=""14"" rx=""2"" ry=""2""/><line x1=""6"" x2=""6.01"" y1=""6"" y2=""6""/><line x1=""6"" x2=""6.01"" y1=""18"" y2=""18""/>" + End,
        ["monitor"] = Stroke + @"<rect width=""20"" height=""14"" x=""2"" y=""3"" rx=""2""/><line x1=""8"" x2=""16"" y1=""21"" y2=""21""/><line x1=""12"" x2=""12"" y1=""17"" y2=""21""/>" + End,
        ["globe"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><path d=""M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20""/><path d=""M2 12h20""/>" + End,
        ["plug"] = Stroke + @"<path d=""M12 22v-5""/><path d=""M9 8V2""/><path d=""M15 8V2""/><path d=""M18 8v5a4 4 0 0 1-4 4h-4a4 4 0 0 1-4-4V8Z""/>" + End,
        ["puzzle"] = Stroke + @"<path d=""M15.39 4.39a1 1 0 0 0 1.68-.474 2.5 2.5 0 1 1 3.014 3.015 1 1 0 0 0-.474 1.68l1.683 1.682a2.414 2.414 0 0 1 0 3.414L19.61 15.39a1 1 0 0 1-1.68-.474 2.5 2.5 0 1 0-3.014 3.015 1 1 0 0 1 .474 1.68l-1.683 1.682a2.414 2.414 0 0 1-3.414 0L8.61 19.61a1 1 0 0 0-1.68.474 2.5 2.5 0 1 1-3.014-3.015 1 1 0 0 0 .474-1.68l-1.683-1.682a2.414 2.414 0 0 1 0-3.414L4.39 8.61a1 1 0 0 1 1.68.474 2.5 2.5 0 1 0 3.014-3.015 1 1 0 0 1-.474-1.68l1.683-1.682a2.414 2.414 0 0 1 3.414 0z""/>" + End,
        ["wrench"] = Stroke + @"<path d=""M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z""/>" + End,
        ["tag"] = Stroke + @"<path d=""M12.586 2.586A2 2 0 0 0 11.172 2H4a2 2 0 0 0-2 2v7.172a2 2 0 0 0 .586 1.414l8.704 8.704a2.426 2.426 0 0 0 3.42 0l6.58-6.58a2.426 2.426 0 0 0 0-3.42z""/><circle cx=""7.5"" cy=""7.5"" r="".5"" fill=""currentColor""/>" + End,
        ["target"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""10""/><circle cx=""12"" cy=""12"" r=""6""/><circle cx=""12"" cy=""12"" r=""2""/>" + End,
        ["code"] = Stroke + @"<polyline points=""16 18 22 12 16 6""/><polyline points=""8 6 2 12 8 18""/>" + End,
        ["mail"] = Stroke + @"<rect width=""20"" height=""16"" x=""2"" y=""4"" rx=""2""/><path d=""m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7""/>" + End,
        ["calendar"] = Stroke + @"<path d=""M8 2v4""/><path d=""M16 2v4""/><rect width=""18"" height=""18"" x=""3"" y=""4"" rx=""2""/><path d=""M3 10h18""/>" + End,
        ["moon"] = Stroke + @"<path d=""M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z""/>" + End,
        ["sun"] = Stroke + @"<circle cx=""12"" cy=""12"" r=""4""/><path d=""M12 2v2""/><path d=""M12 20v2""/><path d=""m4.93 4.93 1.41 1.41""/><path d=""m17.66 17.66 1.41 1.41""/><path d=""M2 12h2""/><path d=""M20 12h2""/><path d=""m6.34 17.66-1.41 1.41""/><path d=""m19.07 4.93-1.41 1.41""/>" + End,
        ["rocket"] = Stroke + @"<path d=""M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z""/><path d=""m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z""/><path d=""M9 12H4s.55-3.03 2-4c1.62-1.08 5 0 5 0""/><path d=""M12 15v5s3.03-.55 4-2c1.08-1.62 0-5 0-5""/>" + End,
        ["headphones"] = Stroke + @"<path d=""M3 14h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a9 9 0 0 1 18 0v7a2 2 0 0 1-2 2h-1a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2h3""/>" + End,
        ["volume-2"] = Stroke + @"<path d=""M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z""/><path d=""M16 9a5 5 0 0 1 0 6""/><path d=""M19.364 18.364a9 9 0 0 0 0-12.728""/>" + End,
        ["image"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2"" ry=""2""/><circle cx=""9"" cy=""9"" r=""2""/><path d=""m21 15-3.086-3.086a2 2 0 0 0-2.828 0L6 21""/>" + End,
        ["chart-bar"] = Stroke + @"<path d=""M3 3v16a2 2 0 0 0 2 2h16""/><path d=""M7 16h8""/><path d=""M7 11h12""/><path d=""M7 6h3""/>" + End,
        ["list-checks"] = Stroke + @"<path d=""m3 17 2 2 4-4""/><path d=""m3 7 2 2 4-4""/><path d=""M13 6h8""/><path d=""M13 12h8""/><path d=""M13 18h8""/>" + End,
        ["calculator"] = Stroke + @"<rect width=""16"" height=""20"" x=""4"" y=""2"" rx=""2""/><line x1=""8"" x2=""16"" y1=""6"" y2=""6""/><line x1=""16"" x2=""16"" y1=""14"" y2=""18""/><path d=""M16 10h.01""/><path d=""M12 10h.01""/><path d=""M8 10h.01""/><path d=""M12 14h.01""/><path d=""M8 14h.01""/><path d=""M12 18h.01""/><path d=""M8 18h.01""/>" + End,
        ["laptop"] = Stroke + @"<path d=""M20 16V7a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v9m16 0H4m16 0 1.28 2.55a1 1 0 0 1-.9 1.45H3.62a1 1 0 0 1-.9-1.45L4 16""/>" + End,
        ["palette"] = Stroke + @"<circle cx=""13.5"" cy=""6.5"" r="".5"" fill=""currentColor""/><circle cx=""17.5"" cy=""10.5"" r="".5"" fill=""currentColor""/><circle cx=""8.5"" cy=""7.5"" r="".5"" fill=""currentColor""/><circle cx=""6.5"" cy=""12.5"" r="".5"" fill=""currentColor""/><path d=""M12 2C6.5 2 2 6.5 2 12s4.5 10 10 10c.926 0 1.648-.746 1.648-1.688 0-.437-.18-.835-.437-1.125-.29-.289-.438-.652-.438-1.125a1.64 1.64 0 0 1 1.668-1.668h1.996c3.051 0 5.555-2.503 5.555-5.554C21.965 6.012 17.461 2 12 2z""/>" + End,
        ["archive-restore"] = Stroke + @"<rect width=""20"" height=""5"" x=""2"" y=""3"" rx=""1""/><path d=""M4 8v11a2 2 0 0 0 2 2h2""/><path d=""M20 8v11a2 2 0 0 1-2 2h-2""/><path d=""m9 15 3-3 3 3""/><path d=""M12 12v9""/>" + End,
        ["hard-drive-download"] = Stroke + @"<path d=""M12 2v8""/><path d=""m16 6-4 4-4-4""/><rect width=""20"" height=""8"" x=""2"" y=""14"" rx=""2""/><path d=""M6 18h.01""/><path d=""M10 18h.01""/>" + End,
        ["mouse-pointer-click"] = Stroke + @"<path d=""M14 4.1 12 6""/><path d=""m5.1 8-2.9-.8""/><path d=""m6 12-1.9 2""/><path d=""M7.2 2.2 8 5.1""/><path d=""M9.037 9.69a.498.498 0 0 1 .653-.653l11 4.5a.5.5 0 0 1-.074.949l-4.349 1.041a1 1 0 0 0-.74.739l-1.04 4.35a.5.5 0 0 1-.95.074z""/>" + End,
        ["sheet"] = Stroke + @"<rect width=""18"" height=""18"" x=""3"" y=""3"" rx=""2"" ry=""2""/><line x1=""3"" x2=""21"" y1=""9"" y2=""9""/><line x1=""3"" x2=""21"" y1=""15"" y2=""15""/><line x1=""9"" x2=""9"" y1=""9"" y2=""21""/><line x1=""15"" x2=""15"" y1=""9"" y2=""21""/>" + End,
        ["file-image"] = Stroke + @"<path d=""M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z""/><path d=""M14 2v4a2 2 0 0 0 2 2h4""/><circle cx=""10"" cy=""12"" r=""2""/><path d=""m20 17-1.296-1.296a2.41 2.41 0 0 0-3.408 0L9 22""/>" + End,
    };
}
