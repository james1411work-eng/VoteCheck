using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace VoteCheck.Core.Models
{
    // An attachment to a session's minutes ("PTK 71/2026 vp Liite 5A"): the statements and
    // motions of no confidence that members handed out in the chamber instead of taking them
    // from a dissenting opinion. The minutes say only that they were handed out.
    //
    // Upstream has it as a PDF and in no other form. The layout is the same throughout the
    // archive: the matter, a heading for the kind of proposal, and under it each proposer —
    // "Saara Hyrkkö (vihr) Hanna Sarkkisen (vas) kannattamana:" — followed by the wording.
    //
    // Drafted law ("Muutosehdotus") is not read. It runs over pages, with tables, and its
    // layout is part of its meaning.
    public sealed class PoytakirjanLiite
    {
        public IReadOnlyList<LiiteEhdotus> Ehdotukset { get; private set; } = Array.Empty<LiiteEhdotus>();

        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

        // What each page carries around the text: "PTK 71/2026 vp Liite 5A", the page number,
        // rules, and the remains of a form field's name.
        private static readonly Regex PageFurniture = new(
            @"^(?:PTK \d+/\d+ vp Liite \w+|\d{1,2}|f?Pöytäkirja|/|[\s—–_-]*)$", RegexOptions.CultureInvariant, RegexTimeout);

        private static readonly Regex Kind = new(
            @"^(?:Lausuma|Kannanotto|Epäluottamus)ehdotu(?:s|kset)$", RegexOptions.CultureInvariant, RegexTimeout);

        // The party also as "Sofia Virta /vihr", and once without the "kannattamana".
        private static readonly Regex Proposer = new(
            @"^(?:[Ee]dustaja )?(?<owner>\p{Lu}[^()/]*?) ?(?:\(\p{Ll}+\)|/\p{Ll}+) [^()/]+ ?(?:\(\p{Ll}+\)|/\p{Ll}+)(?: kannattamana)? ?:$",
            RegexOptions.CultureInvariant, RegexTimeout);

        // "1. Eduskunta edellyttää", with the quotation mark before the number or after it.
        private static readonly Regex Numbered = new(
            @"^[""”“]?(?<n>\d+)\. ?[""”“]?(?=Eduskunta\b)", RegexOptions.CultureInvariant, RegexTimeout);

        // A word divided at the end of a line. "Maahanmuutto- ja" is not one, and in "90-luvun"
        // and "EU-maiden" the hyphen is the word's own.
        private static readonly Regex Divided = new(
            @"(?:(?<=\p{Ll})-|(?<=[\d\p{Lu}]-))\n(?=\p{Ll})(?!(?:ja|tai|sekä|eli)\b(?!-))", RegexOptions.CultureInvariant, RegexTimeout);

        // Null when the file is not a PDF this can read, which asking again would not change.
        public static PoytakirjanLiite? Parse(byte[] pdf)
        {
            try
            {
                using var document = PdfDocument.Open(pdf);
                return Parse(document.GetPages().SelectMany(Lines).ToList());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        }

        private static IEnumerable<string> Lines(UglyToad.PdfPig.Content.Page page) =>
            page.GetWords()
                .GroupBy(w => Math.Round(w.Letters[0].StartBaseLine.Y))
                .OrderByDescending(line => line.Key)
                .Select(line => string.Join(" ", line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)));

        internal static PoytakirjanLiite Parse(IReadOnlyList<string> lines)
        {
            var attachment = new PoytakirjanLiite();
            var body = lines
                .Select(l => l.Trim())
                .Where(l => !PageFurniture.IsMatch(l))
                .SkipWhile(l => !Kind.IsMatch(l))
                .Skip(1)
                .ToList();

            // Anything between the heading and the first proposer is a layout this does not know.
            if (body.Count == 0 || !Proposer.IsMatch(body[0]))
                return attachment;

            var proposals = new List<LiiteEhdotus>();
            var owner = "";
            var wording = new List<string>();
            void Finish()
            {
                if (owner.Length > 0)
                    proposals.Add(new LiiteEhdotus { Tekija = owner, Tekstit = Statements(wording) });
                wording = new List<string>();
            }

            foreach (var line in body)
            {
                if (Proposer.Match(line) is { Success: true } proposer)
                {
                    Finish();
                    owner = proposer.Groups["owner"].Value.Trim();
                }
                else
                {
                    wording.Add(line);
                }
            }
            Finish();

            attachment.Ehdotukset = proposals;
            return attachment;
        }

        // One member's texts in order: numbered from 1 without a gap, or a single one. None
        // when they are neither.
        private static IReadOnlyList<string> Statements(IReadOnlyList<string> lines)
        {
            var parts = new List<(int? Number, List<string> Lines)>();
            foreach (var line in lines)
            {
                if (Numbered.Match(line) is { Success: true } start)
                    parts.Add((int.Parse(start.Groups["n"].Value), new List<string> { line[start.Length..] }));
                else if (parts.Count == 0)
                    parts.Add((null, new List<string> { line }));
                else
                    parts[^1].Lines.Add(line);
            }

            var single = parts.Count == 1 && parts[0].Number == null;
            if (!single && !parts.Select((p, i) => p.Number == i + 1).All(ok => ok))
                return Array.Empty<string>();

            return parts
                .Select(p => Divided.Replace(string.Join("\n", p.Lines), "").Replace('\n', ' ').Trim(' ', '"', '”', '“'))
                .ToList();
        }

        // Fills in the text a side refers to, when this attachment has it. Returns whether it
        // did. The proposer must have as many texts here as the minutes counted.
        public bool Resolve(PoytakirjaVaihtoehto option, string attachment)
        {
            if (option.Osat.Count > 0)
                return option.Osat.Count(o => Resolve(o, attachment)) > 0;

            if (option.Liite is not { } reference || reference.Edktunnus != attachment)
                return false;

            var theirs = Ehdotukset.Where(e => Poytakirja.SameMember(e.Tekija, reference.Tekija)).ToList();
            if (theirs.Count != 1 || theirs[0].Tekstit.Count != reference.Maara || theirs[0].Tekstit[reference.Numero - 1].Length == 0)
                return false;

            option.Teksti = theirs[0].Tekstit[reference.Numero - 1];
            option.Kohta = reference.Nimi;
            return true;
        }
    }

    // One member's proposals in an attachment.
    public sealed class LiiteEhdotus
    {
        public string Tekija { get; init; } = "";
        public IReadOnlyList<string> Tekstit { get; init; } = Array.Empty<string>();
    }

    // Which text in an attachment to the minutes a side of a vote is.
    public sealed class LiiteViite
    {
        // The attachment's document, and what the minutes call it: "Pöytäkirjan liite 5A".
        public string Edktunnus { get; init; } = "";
        public string Nimi { get; init; } = "";

        public string Tekija { get; init; } = "";
        public int Numero { get; init; }

        // How many texts the minutes said the member handed out.
        public int Maara { get; init; }
    }
}
