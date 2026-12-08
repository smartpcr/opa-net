// -----------------------------------------------------------------------
// <copyright file="SourceMask.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

/// <summary>
/// Splits C# source into two same-length views for <see cref="HygieneScanner"/>: <c>Code</c> keeps code and blanks
/// comments and string/char literal content; <c>Literals</c> keeps only string/char literal content. Line breaks are
/// kept in both, so line numbers agree with the source. Interpolation holes count as code.
/// </summary>
internal sealed class SourceMask
{
    private readonly string source;
    private readonly char[] code;
    private readonly char[] literals;
    private int index;

    private SourceMask(string source)
    {
        this.source = source;
        this.code = new char[source.Length];
        this.literals = new char[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            this.code[i] = this.literals[i] = c is '\n' or '\r' ? c : ' ';
        }
    }

    /// <summary>Splits <paramref name="source"/> into its code and literal views.</summary>
    /// <param name="source">The C# source.</param>
    /// <returns>The two views, each as long as the source.</returns>
    public static (string Code, string Literals) Split(string source)
    {
        var mask = new SourceMask(source);
        mask.RunCode(inHole: false);
        return (new string(mask.code), new string(mask.literals));
    }

    private int Length => this.source.Length;

    private char At(int i) => i < this.Length ? this.source[i] : '\0';

    private void RunCode(bool inHole)
    {
        var depth = 0;
        while (this.index < this.Length)
        {
            var c = this.source[this.index];
            var next = this.At(this.index + 1);
            if (c == '/' && next == '/')
            {
                while (this.index < this.Length && this.source[this.index] != '\n')
                {
                    this.index++;
                }

                continue;
            }

            if (c == '/' && next == '*')
            {
                var end = this.source.IndexOf("*/", this.index + 2, StringComparison.Ordinal);
                this.index = end < 0 ? this.Length : end + 2;
                continue;
            }

            if (c == '\'')
            {
                this.CharLiteral();
                continue;
            }

            if ((c is '"' or '$' or '@') && this.TryString())
            {
                continue;
            }

            if (inHole)
            {
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    if (depth == 0)
                    {
                        return;
                    }

                    depth--;
                }
            }

            this.code[this.index] = c;
            this.index++;
        }
    }

    private void CharLiteral()
    {
        this.index++;
        while (this.index < this.Length)
        {
            var c = this.source[this.index];
            if (c is '\n')
            {
                return;
            }

            if (c == '\\')
            {
                this.Keep(this.index);
                this.Keep(this.index + 1);
                this.index += 2;
                continue;
            }

            this.index++;
            if (c == '\'')
            {
                return;
            }

            this.Keep(this.index - 1);
        }
    }

    private bool TryString()
    {
        var j = this.index;
        var dollars = 0;
        var verbatim = false;
        while (j < this.Length && this.source[j] is '$' or '@')
        {
            if (this.source[j] == '$')
            {
                dollars++;
            }
            else
            {
                verbatim = true;
            }

            j++;
        }

        if (this.At(j) != '"')
        {
            return false;
        }

        var quotes = 0;
        while (this.At(j + quotes) == '"')
        {
            quotes++;
        }

        if (quotes >= 3 && !verbatim)
        {
            this.index = j + quotes;
            this.RawBody(quotes, dollars);
            return true;
        }

        this.index = j + 1;
        if (verbatim)
        {
            this.VerbatimBody(dollars > 0);
        }
        else
        {
            this.RegularBody(dollars > 0);
        }

        return true;
    }

    private void RegularBody(bool interpolated)
    {
        while (this.index < this.Length)
        {
            var c = this.source[this.index];
            if (c is '\n' or '\r')
            {
                return;
            }

            if (c == '\\')
            {
                this.Keep(this.index);
                this.Keep(this.index + 1);
                this.index += 2;
                continue;
            }

            if (c == '"')
            {
                this.index++;
                return;
            }

            if (interpolated && this.Hole(c))
            {
                continue;
            }

            this.Keep(this.index);
            this.index++;
        }
    }

    private void VerbatimBody(bool interpolated)
    {
        while (this.index < this.Length)
        {
            var c = this.source[this.index];
            if (c == '"')
            {
                if (this.At(this.index + 1) == '"')
                {
                    this.Keep(this.index);
                    this.Keep(this.index + 1);
                    this.index += 2;
                    continue;
                }

                this.index++;
                return;
            }

            if (interpolated && this.Hole(c))
            {
                continue;
            }

            this.Keep(this.index);
            this.index++;
        }
    }

    private void RawBody(int quotes, int dollars)
    {
        var terminator = new string('"', quotes);
        while (this.index < this.Length)
        {
            if (string.CompareOrdinal(this.source, this.index, terminator, 0, quotes) == 0)
            {
                this.index += quotes;
                return;
            }

            if (dollars > 0 && this.source[this.index] == '{')
            {
                var run = 0;
                while (this.At(this.index + run) == '{')
                {
                    run++;
                }

                if (run >= dollars)
                {
                    for (var k = 0; k < run - dollars; k++)
                    {
                        this.Keep(this.index + k);
                    }

                    this.index += run;
                    this.RunCode(inHole: true);
                    this.SkipClosingBraces(dollars);
                    continue;
                }

                for (var k = 0; k < run; k++)
                {
                    this.Keep(this.index + k);
                }

                this.index += run;
                continue;
            }

            this.Keep(this.index);
            this.index++;
        }
    }

    // A '{' in a regular or verbatim interpolated string opens a hole unless doubled ("{{" is a literal brace).
    private bool Hole(char c)
    {
        if (c != '{')
        {
            return false;
        }

        if (this.At(this.index + 1) == '{')
        {
            this.Keep(this.index);
            this.Keep(this.index + 1);
            this.index += 2;
            return true;
        }

        this.index++;
        this.RunCode(inHole: true);
        this.SkipClosingBraces(1);
        return true;
    }

    private void SkipClosingBraces(int count)
    {
        for (var k = 0; k < count && this.At(this.index) == '}'; k++)
        {
            this.index++;
        }
    }

    private void Keep(int i)
    {
        if (i < this.Length && this.source[i] is not ('\n' or '\r'))
        {
            this.literals[i] = this.source[i];
        }
    }
}
