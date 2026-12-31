// -----------------------------------------------------------------------
// <copyright file="ChatPane.Images.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class ChatPane
{
    private ChatAttachment? _preview;

    private float _zoom = 1;

    private void Attachments(Conversation session)
    {
        var scale = ui.Scale;
        using var strip = ImGuiRaii.Child("Images", new Vector2(0, 75 * scale), ImGuiChildFlags.None,
            ImGuiWindowFlags.HorizontalScrollbar);
        if (!strip)
        {
            return;
        }

        for (var i = 0; i < session.Images.Count; i++)
        {
            using var id = ImGuiRaii.ID(i);
            if (i > 0)
            {
                Gui.SameLine();
            }

            var item = session.Images[i];
            var at = Gui.GetCursorScreenPos();
            var extent = new Vector2(74, 63) * scale;
            var draw = Gui.GetWindowDrawList();
            var available = window.TryPreview(item.Image.Content, out var texture, out var size);
            using (ImGuiRaii.StyleColor(ImGuiCol.Button, ui.Rail))
            using (ImGuiRaii.Disabled(!available))
            {
                if (Gui.Button("##view", extent))
                {
                    _preview = item;
                    _zoom = 1;
                }
            }

            if (Gui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Gui.SetTooltip($"{item.Name}   ·   {Math.Max(1, item.Image.Content.Length / 1024)} KB");
            }

            if (available)
            {
                var fit = size * Math.Min((extent.X - (8 * scale)) / size.X, (extent.Y - (8 * scale)) / size.Y);
                var point = at + ((extent - fit) / 2);
                draw.AddImage(texture, point, point + fit);
            }
            else
            {
                using var font = ImGuiRaii.Font(Gui.GetFont(), 12 * scale);
                draw.AddText(at + (new Vector2(9, 25) * scale), Gui.GetColorU32(ui.Muted), Path.GetExtension(item.Name));
            }

            draw.AddRect(at, at + extent, Gui.GetColorU32(ImGuiCol.Border), 8 * scale);
            Gui.SameLine(0, 1 * scale);
            if (ui.IconButton(Glyph.Close, "Remove image", !model.Busy, ui.Muted))
            {
                session.Images.RemoveAt(i);
                break;
            }
        }
    }

    private void ImageReader(ChatAttachment item)
    {
        if (ui.IconButton(Glyph.Back, "Back to chat (Esc)"))
        {
            CloseReader();
        }

        Gui.SameLine();
        if (ui.Action("Fit"))
        {
            _zoom = 1;
        }

        Gui.SameLine();
        if (ui.Action("−"))
        {
            _zoom = Math.Max(0.25f, _zoom / 1.25f);
        }

        Gui.SameLine();
        if (ui.Action("+"))
        {
            _zoom = Math.Min(8, _zoom * 1.25f);
        }

        Gui.SameLine();
        ui.Hint(item.Name);
        using var content = ImGuiRaii.Child("Image", Vector2.Zero, ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
        if (!content || !window.TryPreview(item.Image.Content, out var texture, out var size))
        {
            return;
        }

        var area = Gui.GetContentRegionAvail();
        var fit = size * Math.Min(area.X / size.X, area.Y / size.Y) * _zoom;
        Gui.SetCursorPos(Vector2.Max(Vector2.Zero, (area - fit) / 2));
        Gui.Image(texture, fit);
    }

    private void PickImage(Conversation session, string[] paths)
    {
        jobs.Run("Attachment", async ct =>
        {
            if (paths.Length == 0)
            {
                var selected = await window.PickPathAsync(false, ct).ConfigureAwait(true);
                if (selected is null)
                {
                    return;
                }

                paths = new string[] { selected, };
            }

            foreach (var path in paths)
            {
                var file = new FileInfo(path);
                if (file.Length > ChatImage.MAX_BYTES)
                {
                    throw new InvalidDataException("Select an image up to 10 MB.");
                }

                var type = file.Extension.ToUpperInvariant() switch
                {
                    ".JPG" or ".JPEG" => "image/jpeg",
                    ".PNG" => "image/png",
                    ".WEBP" => "image/webp",
                    _ => throw new InvalidDataException("Unsupported image type."),
                };
                var bytes = await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(true);
                session.Images.Add(new(file.Name, new(type, bytes)));
            }
        });
    }
}