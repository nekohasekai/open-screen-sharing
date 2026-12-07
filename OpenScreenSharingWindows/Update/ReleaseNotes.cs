using System.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing.Update;

public static class ReleaseNotes
{
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    public static void Render(RichTextBlock block, string markdown)
    {
        block.Blocks.Clear();
        var paragraph = new Paragraph();
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }
            AppendInlines(paragraph.Inlines, lines[index]);
        }
        block.Blocks.Add(paragraph);
    }

    private static void AppendInlines(InlineCollection inlines, string text)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length > 0)
            {
                inlines.Add(new Run { Text = plain.ToString() });
                plain.Clear();
            }
        }

        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '\\' && index + 1 < text.Length && char.IsAscii(text[index + 1]) &&
                (char.IsPunctuation(text[index + 1]) || char.IsSymbol(text[index + 1])))
            {
                plain.Append(text[index + 1]);
                index += 2;
                continue;
            }
            if (character == '`' && text.IndexOf('`', index + 1) is var codeEnd and > 0)
            {
                Flush();
                inlines.Add(new Run { Text = text[(index + 1)..codeEnd], FontFamily = CodeFont });
                index = codeEnd + 1;
                continue;
            }
            if (character == '*' && index + 1 < text.Length && text[index + 1] == '*' &&
                text.IndexOf("**", index + 2, StringComparison.Ordinal) is var strongEnd and > 0)
            {
                Flush();
                var bold = new Bold();
                AppendInlines(bold.Inlines, text[(index + 2)..strongEnd]);
                inlines.Add(bold);
                index = strongEnd + 2;
                continue;
            }
            if (character == '*' && index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1]) &&
                text.IndexOf('*', index + 1) is var emphasisEnd and > 0)
            {
                Flush();
                var italic = new Italic();
                AppendInlines(italic.Inlines, text[(index + 1)..emphasisEnd]);
                inlines.Add(italic);
                index = emphasisEnd + 1;
                continue;
            }
            if (character == '[' &&
                text.IndexOf("](", index + 1, StringComparison.Ordinal) is var labelEnd and > 0 &&
                text.IndexOf(')', labelEnd + 2) is var targetEnd and > 0 &&
                Uri.TryCreate(text[(labelEnd + 2)..targetEnd], UriKind.Absolute, out var target))
            {
                Flush();
                var link = new Hyperlink { NavigateUri = target };
                AppendInlines(link.Inlines, text[(index + 1)..labelEnd]);
                inlines.Add(link);
                index = targetEnd + 1;
                continue;
            }
            plain.Append(character);
            index++;
        }
        Flush();
    }
}
