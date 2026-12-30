using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VoteCheck.Core.Models;

namespace VoteCheck.Core.Tests
{
    // The forms in which minutes and committee reports state a proposal, beyond the ones in the
    // captured fixtures. Each sentence is upstream's own, from the vote named beside it; the XML
    // around it is only as much as the parsers read.
    [TestClass]
    public class ProposalFormsTests
    {
        private static PoytakirjaAanestys Vote(string setup, params string[] paragraphs) =>
            Poytakirja.Parse("EDK", $"""
                <Poytakirja><Asiakohta>
                {string.Concat(paragraphs.Select(p => $"<KappaleKooste>{p}</KappaleKooste>"))}
                <AanestysKappaleKooste>{setup}<AanestysViite valtiopaivavuosiNroTeksti="2026" kokousNroTeksti="1" aanestysNroTeksti="1"/><AanestysTulos/></AanestysKappaleKooste>
                </Asiakohta></Poytakirja>
                """).Aanestykset.Single();

        private static Mietinto Report(params (string Title, string Statements)[] dissents) =>
            Mietinto.Parse($"""
                <Mietinto>{string.Concat(dissents.Select(d =>
                    $"<JasenMielipideOsa><OtsikkoTeksti>{d.Title}</OtsikkoTeksti><SuppeaLausumaKannanottoOsa>{d.Statements}</SuppeaLausumaKannanottoOsa></JasenMielipideOsa>"))}</Mietinto>
                """);

        private static string Heading(string text) => $"<LihavaKursiiviOtsikkoTeksti>{text}</LihavaKursiiviOtsikkoTeksti>";
        private static string Paragraph(string text) => $"<SisennettyKappaleKooste><KursiiviTeksti>{text}</KursiiviTeksti></SisennettyKappaleKooste>";

        [TestMethod]
        public void RejectingTheLaw_IsNotWhatAVoteOnTheMembersStatementIsAbout()
        {
            // 2025-130-6. The page said Ei meant rejecting the law; it meant adding a statement.
            var vote = Vote("Mietintö ”jaa”, Lauri Lylyn lausumaehdotus ”ei”.",
                "Keskustelussa edustaja Lauri Lyly on edustaja Piritta Rantasen kannattamana ehdottanut, että lakiehdotus hylätään.",
                "Keskustelussa edustaja Lauri Lyly on edustaja Piritta Rantasen kannattamana tehnyt vastalauseen 1 mukaisen lausumaehdotuksen.");

            Assert.AreEqual("", vote.Ei!.Teksti);
            Assert.IsTrue(Report(("Vastalause 1 /sd", Heading("Vastalauseen lausumaehdotus") + Paragraph("Eduskunta edellyttää A."))).Resolve(vote.Ei));
            Assert.AreEqual("Eduskunta edellyttää A.", vote.Ei.Teksti);
            Assert.AreEqual("Vastalause 1", vote.Ei.Kohta);
        }

        [TestMethod]
        public void SeveralMembersProposals_AreAllShownUnderTheirNames()
        {
            // 2023-76-172, with the list's missing space from 2023-76-66.
            var vote = Vote("Mietintö ”jaa”, Joona Räsäsen ehdotus 63 ja Saara Hyrkön ehdotus 64 ”ei”.",
                "63.Joona Räsänen (sd) Pia Viitasen (sd) kannattamana 29.80.30: Lisätään 860 000 euroa ostotukeen.",
                "64. Saara Hyrkkö (vihr) Krista Mikkosen (vihr) kannattamana 29.80.30: Lisätään 860 000 euroa ostotuen säilyttämiseen.");

            Assert.AreEqual("Joona Räsäsen ehdotus 63 ja Saara Hyrkön ehdotus 64", vote.Ei!.Nimi);
            Assert.AreEqual(
                "Joona Räsäsen ehdotus 63 (29.80.30): Lisätään 860 000 euroa ostotukeen.\n"
                + "Saara Hyrkön ehdotus 64 (29.80.30): Lisätään 860 000 euroa ostotuen säilyttämiseen.",
                vote.Ei.Teksti);
        }

        [TestMethod]
        public void SeveralMembersProposals_ShowNothingWhileOneIsMissing()
        {
            var vote = Vote("Mietintö ”jaa”, Joona Räsäsen ehdotus 63 ja Saara Hyrkön ehdotus 64 ”ei”.",
                "63. Joona Räsänen (sd) Pia Viitasen (sd) kannattamana 29.80.30: Lisätään 860 000 euroa ostotukeen.");

            Assert.AreEqual("", vote.Ei!.Teksti);
            Assert.AreEqual("", vote.Ei.Kohta);
        }

        [TestMethod]
        public void MembersSharingOneNoun_AreReadApart()
        {
            // 2023-62-11: the clauses are joined by commas alone, and each keeps its own dissent.
            var vote = Vote("3) Mietintö ”jaa”, Petri Honkosen ja Saara Hyrkön ehdotukset ”ei”.",
                "Yleiskeskustelussa Joona Räsänen on Aki Lindénin kannattamana ehdottanut, että lakiehdotukset hyväksytään vastalauseen 1 mukaisena, "
                + "Petri Honkonen on Anne Kalmarin kannattamana ehdottanut, että lakiehdotukset hyväksytään vastalauseen 2 mukaisena, "
                + "ja Saara Hyrkkö on Krista Mikkosen kannattamana ehdottanut, että 1. lakiehdotus hyväksytään vastalauseen 3 mukaisena.");

            Assert.AreEqual(
                "Petri Honkosen ehdotus: Lakiehdotukset hyväksytään vastalauseen 2 mukaisena.\n"
                + "Saara Hyrkön ehdotus: 1. lakiehdotus hyväksytään vastalauseen 3 mukaisena.",
                vote.Ei!.Teksti);
        }

        [TestMethod]
        public void SameNumberFromTwoMembers_GoesByTheName()
        {
            // 2024-71-1: one item with two lists, both starting from 1.
            var vote = Vote("Mietintö ”jaa”, Hanna Sarkkisen ehdotus 1 ”ei”.",
                "1. Hanna Sarkkinen (vas) Minja Koskelan (vas) kannattamana 23.10.88: Lisätään 200 000 euroa.",
                "1. Markus Lohi (kesk) Eerikki Viljasen (kesk) kannattamana ehdottaa: Eduskunta toteaa.");

            Assert.AreEqual("Lisätään 200 000 euroa.", vote.Ei!.Teksti);
        }

        [TestMethod]
        public void ProposalAgainstTheSpeakersCouncil_IsRead()
        {
            var vote = Vote("Puhemiesneuvoston ehdotus ”jaa”, Inka Hopsun ehdotus ”ei”.",
                "Keskustelussa edustaja Inka Hopsu on edustaja Hanna Holopaisen kannattamana vastoin puhemiesneuvoston ehdotusta ehdottanut, että asia lähetetään hallintovaliokuntaan. — Selonteko ruotsiksi.");

            Assert.AreEqual("Asia lähetetään hallintovaliokuntaan.", vote.Ei!.Teksti);
        }

        [TestMethod]
        public void DateInTheSentence_DoesNotEndIt()
        {
            var vote = Vote("Anne Rintamäen ehdotus ”jaa”, Piritta Rantasen ehdotus ”ei”.",
                "Keskustelussa edustaja Piritta Rantanen on edustaja Pinja Perholehdon kannattamana ehdottanut, että asia pannaan pöydälle tiistaina 19.3.2024 pidettävään täysistuntoon. Lisäksi asiasta keskusteltiin.");

            Assert.AreEqual("Asia pannaan pöydälle tiistaina 19.3.2024 pidettävään täysistuntoon.", vote.Ei!.Teksti);
        }

        [TestMethod]
        public void MotionsOfNoConfidence_SayInWhom()
        {
            var one = Vote("Luottamuslause ministeri Arto Satoselle ”jaa”, Matias Mäkysen ehdotus ”ei”.",
                "Keskustelussa edustaja Matias Mäkynen on edustaja Timo Furuholmin kannattamana tehnyt ehdotuksen epäluottamuslauseen antamisesta ministeri Arto Satoselle.");
            var many = Vote("1) Krista Mikkosen ehdotus ”jaa”, Jussi Saramon ehdotus ”ei”.",
                "Keskustelussa ovat edustaja Markus Lohi edustaja Eeva Kallin kannattamana, edustaja Krista Mikkonen edustaja Oras Tynkkysen kannattamana ja edustaja Jussi Saramo edustaja Hanna Sarkkisen kannattamana tehneet ehdotukset epäluottamuslauseen antamisesta valtioneuvostolle.");

            Assert.AreEqual("Ehdotus epäluottamuslauseen antamisesta ministeri Arto Satoselle.", one.Ei!.Teksti);
            Assert.AreEqual("Ehdotus epäluottamuslauseen antamisesta valtioneuvostolle.", many.Jaa!.Teksti);
            Assert.AreEqual("Ehdotus epäluottamuslauseen antamisesta valtioneuvostolle.", many.Ei!.Teksti);
        }

        [TestMethod]
        public void UnsecondedMotion_DoesNotHideTheOthers()
        {
            // 2026-84-1.
            const string Sentence = "Keskustelussa ovat edustaja Anne Kalmari edustaja Eerikki Viljasen kannattamana, edustaja Sofia Virta edustaja Tiina Elon kannattamana ja edustaja Mai Kivelä tehneet ehdotukset epäluottamuslauseen antamisesta valtioneuvostolle.";
            var vote = Vote("Anne Kalmarin ehdotus ”jaa”, Sofia Virran ehdotus ”ei”.", Sentence);

            Assert.AreEqual("Ehdotus epäluottamuslauseen antamisesta valtioneuvostolle.", vote.Jaa!.Teksti);
            Assert.AreEqual("Ehdotus epäluottamuslauseen antamisesta valtioneuvostolle.", vote.Ei!.Teksti);
            Assert.AreEqual("", Vote("Anne Kalmarin ehdotus ”jaa”, Mai Kivelän ehdotus ”ei”.", Sentence).Ei!.Teksti);
        }

        [TestMethod]
        public void SecondingAMotion_IsNotMakingIt()
        {
            var vote = Vote("Luottamuslause valtioneuvostolle ”jaa”, Hanna Sarkkisen ehdotus ”ei”.",
                "Keskustelussa ovat Jussi Saramo Hanna Sarkkisen kannattamana ja Krista Mikkonen Oras Tynkkysen kannattamana tehneet ehdotukset epäluottamuslauseen antamisesta valtioneuvostolle.");

            Assert.AreEqual("", vote.Ei!.Teksti);
        }

        [TestMethod]
        public void StatementsFromTwoSources_AreNotGuessedBetween()
        {
            // Two statements numbered 1, one from the dissent and one handed out in the chamber.
            var paragraphs = new[]
            {
                "Keskustelussa edustaja Ilmari Nurminen on edustaja Li Anderssonin kannattamana tehnyt vastalauseen 2 mukaiset kaksi lausumaehdotusta.",
                "Lisäksi keskustelussa edustaja Ilmari Nurminen on edustaja Li Anderssonin kannattamana tehnyt kaksi lausumaehdotusta, jotka on monistettuna jaettu edustajille.",
            };

            Assert.IsNull(Vote("Mietintö ”jaa”, Ilmari Nurmisen ehdotus 1 ”ei”.", paragraphs).Ei!.Viite);
            // Unless the vote says which, as 2023-33-5 does.
            Assert.AreEqual(2, Vote("Mietintö ”jaa”, Ilmari Nurmisen vastalauseen 2 mukainen ehdotus 1 ”ei”.", paragraphs).Ei!.Viite?.Vastalause);
        }

        [TestMethod]
        public void DissentTitles_MayNameTheParties()
        {
            var report = Report(("Vastalause 1 /sd", ""), ("Vastalause 2 /vihr+vas", ""), ("Vastalause vas, vihr.", ""), ("Eriävä mielipide", ""));

            CollectionAssert.AreEqual(new int?[] { 1, 2, null }, report.Vastalauseet.Select(v => v.Numero).ToArray());
        }

        [TestMethod]
        public void DissentStatements_AreReadHoweverTheyAreNumbered()
        {
            string A = "Eduskunta edellyttää A.", B = "Eduskunta edellyttää B.";
            var report = Report(
                ("Vastalause 1", Paragraph("että hyväksytään yksi lausuma.") + Heading("Vastalauseen lausumaehdotus") + Paragraph(A)),
                ("Vastalause 2", Heading("Vastalauseen lausumaehdotus 1") + Paragraph(A) + Heading("Vastalauseen lausumaehdotus 2") + Paragraph(B)),
                ("Vastalause 3", Heading("Vastalauseen lausumaehdotukset") + Paragraph(A) + Paragraph(B)),
                ("Vastalause 4", Heading("Vastalauseen lausumaehdotukset") + Paragraph("1. " + A) + Paragraph("3. " + B)),
                ("Vastalause 5", Heading("Vastalauseen lausumaehdotukset") + Paragraph(A) + Paragraph("ja lisäksi jotakin.")));

            CollectionAssert.AreEqual(new[] { A }, report.Vastalauseet[0].Lausumat.ToArray(), "the motion before the heading is not a statement");
            CollectionAssert.AreEqual(new[] { A, B }, report.Vastalauseet[1].Lausumat.ToArray());
            CollectionAssert.AreEqual(new[] { A, B }, report.Vastalauseet[2].Lausumat.ToArray());
            Assert.AreEqual(0, report.Vastalauseet[3].Lausumat.Count, "a skipped number");
            Assert.AreEqual(0, report.Vastalauseet[4].Lausumat.Count, "a paragraph that is not a statement");
        }

        [TestMethod]
        public void VerbBeforeTheNames_IsRead()
        {
            // 2023-64-10 and -14: the second member's verb is left out.
            const string Sentence = "Keskustelussa Kim Berg on Laura Meriluodon kannattamana ehdottanut, että lakiehdotukset hylätään. "
                + "Lisäksi keskustelussa on Kim Berg Laura Meriluodon kannattamana tehnyt vastalauseen 1 mukaiset neljä lausumaehdotusta "
                + "ja Pekka Aittakumpu Vesa Kallion kannattamana vastalauseen 2 mukaisen lausumaehdotuksen. Selonteko hyväksyttiin.";

            var first = Vote("Mietintö ”jaa”, Kim Bergin lausumaehdotus 3 ”ei”.", Sentence).Ei!.Viite!;
            Assert.AreEqual((1, 3, 4), (first.Vastalause, first.Lausuma, first.Maara));
            var second = Vote("Mietintö ”jaa”, Pekka Aittakummun lausumaehdotus ”ei”.", Sentence).Ei!.Viite!;
            Assert.AreEqual((2, 1, 1), (second.Vastalause, second.Lausuma, second.Maara));
            Assert.IsNull(Vote("Mietintö ”jaa”, Laura Meriluodon lausumaehdotus 1 ”ei”.", Sentence).Ei!.Viite, "the seconder");

            // 2025-69-1, with titles.
            Assert.AreEqual(3, Vote("Mietintö ”jaa”, Vesa Kallion ehdotus 1 ”ei”.",
                "Keskustelussa on edustaja Vesa Kallio edustaja Petri Honkosen kannattamana tehnyt vastalauseen 1 mukaiset kolme lausumaehdotusta.").Ei!.Viite?.Maara);
        }

        [TestMethod]
        public void DissentAndHandedOutStatements_AreToldApartByTheVote()
        {
            // 2026-71-20: "ehdotus 2" exists twice, in the dissent and in what was handed out.
            const string Sentence = "Keskustelussa edustaja Saara Hyrkkö on edustaja Hanna Sarkkisen kannattamana tehnyt vastalauseen mukaiset kolme "
                + "lausumaehdotusta ja lisäksi kaksi lausumaehdotusta, jotka on toimitettu edustajille. (Pöytäkirjan liite 5A)";

            Assert.AreEqual((2, 3), Vote("Mietintö ”jaa”, Saara Hyrkön vastalauseen mukainen ehdotus 2 ”ei”.", Sentence).Ei!.Viite is { } v ? (v.Lausuma, v.Maara) : default);
            Assert.IsNull(Vote("Mietintö ”jaa”, Saara Hyrkön ehdotus 2 ”ei”.", Sentence).Ei!.Viite);
        }

        [TestMethod]
        public void SurnameAlone_IsUsedOnlyWhenOneProposerHasIt()
        {
            // 2024-53-2.
            const string Lyly = "Keskustelussa edustaja Lauri Lyly on edustaja Jouni Ovaskan kannattamana tehnyt vastalauseen 1 mukaiset kolme lausumaehdotusta.";
            Assert.AreEqual(2, Vote("Mietintö ”jaa”, edustaja Lylyn lausumaehdotus 2 ”ei”.", Lyly).Ei!.Viite?.Lausuma);

            Assert.IsNull(Vote("Mietintö ”jaa”, edustaja Räsäsen ehdotus 1 ”ei”.",
                "Keskustelussa edustaja Hanna Räsänen on edustaja Mika Riipin kannattamana tehnyt vastalauseen 1 mukaiset kolme lausumaehdotusta.",
                "Keskustelussa edustaja Joona Räsänen on edustaja Pia Viitasen kannattamana ehdottanut, että asia palautetaan valiokuntaan.").Ei!.Viite);
        }

        [TestMethod]
        public void AllOfADissentsStatements_NeedNoCount()
        {
            // 2026-52-2.
            var vote = Vote("Mietintö ”jaa”, Pia Lohikosken ehdotus 2 ”ei”.",
                "Keskustelussa edustaja Pia Lohikoski on edustaja Lauri Lylyn kannattamana tehnyt vastalauseen mukaiset lausumaehdotukset.");

            Assert.IsTrue(Report(("Vastalause", Heading("Vastalauseen lausumaehdotukset") + Paragraph("1. Eduskunta edellyttää A.") + Paragraph("2. Eduskunta edellyttää B."))).Resolve(vote.Ei!));
            Assert.AreEqual("Eduskunta edellyttää B.", vote.Ei!.Teksti);
        }

        [TestMethod]
        public void StatementsAmongTheMotions_AreRead()
        {
            // The agriculture committee's reports: MmVM 3/2023, and MmVM 14/2026 with a heading.
            static string Dissent(string title, string body) => $"<JasenMielipideOsa><OtsikkoTeksti>{title}</OtsikkoTeksti><PonsiOsa>{body}</PonsiOsa></JasenMielipideOsa>";
            var report = Mietinto.Parse("<Mietinto>"
                + Dissent("Vastalause 1", Paragraph("että hyväksytään yksi lausuma (Vastalauseen lausumaehdotus)") + Paragraph("Eduskunta edellyttää A."))
                + Dissent("Vastalause 2", Paragraph("ja että hyväksytään kaksi lausumaa. (Vastalauseen lausumaehdotukset)")
                    + "<KappaleKooste>Vastalauseen lausumaehdotukset</KappaleKooste>" + Paragraph("1. Eduskunta edellyttää B.") + Paragraph("2. Eduskunta edellyttää C."))
                + Dissent("Vastalause 3", Paragraph("että lakiehdotus hylätään."))
                + "</Mietinto>");

            CollectionAssert.AreEqual(new[] { "Eduskunta edellyttää A." }, report.Vastalauseet[0].Lausumat.ToArray());
            CollectionAssert.AreEqual(new[] { "Eduskunta edellyttää B.", "Eduskunta edellyttää C." }, report.Vastalauseet[1].Lausumat.ToArray());
            Assert.AreEqual(0, report.Vastalauseet[2].Lausumat.Count);
            Assert.IsFalse(report.Vastalauseet[2].EhdottaaLausumia);
        }

        [TestMethod]
        public void UnnamedDissent_IsTheOnlyOneWithStatements()
        {
            string one = Heading("Vastalauseen lausumaehdotus") + Paragraph("Eduskunta edellyttää A.");
            PoytakirjaVaihtoehto Side() => Vote("Mietintö ”jaa”, Johannes Yrttiahon ehdotus ”ei”.",
                "Keskustelussa edustaja Johannes Yrttiaho on edustaja Pia Lohikosken kannattamana tehnyt vastalauseen mukaisen lausumaehdotuksen.").Ei!;
            string Without(string title) => $"<JasenMielipideOsa><OtsikkoTeksti>{title}</OtsikkoTeksti></JasenMielipideOsa>";
            string With(string title, string statements) => $"<JasenMielipideOsa><OtsikkoTeksti>{title}</OtsikkoTeksti><SuppeaLausumaKannanottoOsa>{statements}</SuppeaLausumaKannanottoOsa></JasenMielipideOsa>";

            Assert.IsTrue(Mietinto.Parse($"<M>{With("Vastalause 1", one)}{Without("Vastalause 2")}</M>").Resolve(Side()));
            // A second with statements, even ones this could not read, leaves it open.
            Assert.IsFalse(Mietinto.Parse($"<M>{With("Vastalause 1", one)}{With("Vastalause 2", Paragraph("jotakin muuta"))}</M>").Resolve(Side()));
        }

        [TestMethod]
        public void UnnumberedDissents_GoByTheirOrder()
        {
            // PuVM 2/2026 titles both "Vastalause"; the minutes call them 1 and 2.
            PoytakirjaVaihtoehto Side(int dissent, string count) => Vote("Mietintö ”jaa”, Atte Harjanteen ehdotus 1 ”ei”.",
                $"Keskustelussa edustaja Atte Harjanne on edustaja Hanna Holopaisen kannattamana tehnyt vastalauseen {dissent} mukaiset {count} lausumaehdotusta.").Ei!;
            var report = Report(
                ("Vastalause", Heading("Vastalauseen lausumaehdotus") + Paragraph("Eduskunta edellyttää A.")),
                ("Vastalause", Heading("Vastalauseen lausumaehdotukset") + Paragraph("1. Eduskunta edellyttää B.") + Paragraph("2. Eduskunta edellyttää C.")));

            var second = Side(2, "kaksi");
            Assert.IsTrue(report.Resolve(second));
            Assert.AreEqual("Eduskunta edellyttää B.", second.Teksti);
            Assert.AreEqual("Vastalause 2", second.Kohta);
            Assert.IsFalse(report.Resolve(Side(1, "kaksi")), "the count disagrees");
            Assert.IsFalse(report.Resolve(Side(3, "kaksi")), "there is no third");
        }
    }
}
