using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VoteCheck.Core;
using VoteCheck.Core.Models;
using VoteCheckWeb.Sync;

namespace VoteCheckWeb.Tests;

// Divisions that turn up behind the cursor: upstream indexed them after ones that sort later,
// so the stored index has already gone past the place they landed in (#84).
[TestClass]
public class LateDivisionTests {

    private TestDb _db = null!;
    private Upstream _upstream = null!;
    private VoteSyncService _sync = null!;

    [TestInitialize]
    public void Setup() {
        _db = new TestDb();
        _upstream = new Upstream();
        _sync = new VoteSyncService(
            _db.Db, _upstream,
            new ConfigurationBuilder().AddInMemoryCollection( new Dictionary<string, string?> {
                ["VoteCheck:SyncPageSize"] = "2",
                ["VoteCheck:SyncRequestDelayMs"] = "0",
            } ).Build(),
            NullLogger<VoteSyncService>.Instance );
    }

    [TestCleanup]
    public void Cleanup() {
        _sync.Dispose();
        _db.Dispose();
    }

    private async Task Cycles( int count ) {
        for ( var i = 0; i < count; i++ ) await _sync.SyncAsync( CancellationToken.None );
    }

    [TestMethod]
    public async Task DivisionsSortedInBehindTheCursor_AreImported() {
        _upstream.Votes.AddRange( [Division( 3 ), Division( 5 )] );
        await Cycles( 1 );

        _upstream.Votes.Insert( 0, Division( 1 ) );
        _upstream.Votes.Insert( 2, Division( 4 ) );
        await Cycles( 2 );

        foreach ( var number in new[] { 1, 3, 4, 5 } )
            Assert.IsNotNull( _db.Queries.GetSession( $"2026-136-{number}" ), $"vote {number}" );
    }

    [TestMethod]
    public async Task CompleteMirror_IsNotWalkedAgain() {
        _upstream.Votes.AddRange( [Division( 1 ), Division( 2 ), Division( 3 )] );
        await Cycles( 1 );
        _upstream.StartIndexes.Clear();

        await Cycles( 3 );

        CollectionAssert.AreEqual( new[] { 3, 3, 3 }, _upstream.StartIndexes );
    }

    [TestMethod]
    public async Task GapThatCannotBeClosed_IsWalkedOncePerTotal() {
        // The same division listed twice: upstream's total is one more than can ever be held.
        _upstream.Votes.AddRange( [Division( 1 ), Division( 1 )] );
        await Cycles( 5 );
        Assert.AreEqual( 2, _upstream.StartIndexes.Count( i => i == 0 ), "the first walk and one more" );

        _upstream.Votes.Add( Division( 2 ) );
        await Cycles( 5 );
        Assert.AreEqual( 3, _upstream.StartIndexes.Count( i => i == 0 ), "a new total earns one more" );
    }

    [TestMethod]
    public async Task LateDivision_GetsItsTextFromMinutesAlreadyRead() {
        _upstream.Minutes = new Poytakirja {
            Edktunnus = "EDK-2026-AK-1",
            Aanestykset = [
                new PoytakirjaAanestys { Valtiopaivavuosi = 2026, Istuntonumero = 136, Aanestysnumero = 1, Asettelu = "first" },
                new PoytakirjaAanestys { Valtiopaivavuosi = 2026, Istuntonumero = 136, Aanestysnumero = 2, Asettelu = "second" },
            ],
        };
        _upstream.Votes.Add( Division( 2 ) );
        await Cycles( 2 );
        Assert.AreEqual( 1, _upstream.MinutesCalls, "read once while nothing is new" );

        _upstream.Votes.Insert( 0, Division( 1 ) );
        await Cycles( 3 );

        Assert.AreEqual( "first", _db.Queries.GetMinutes( "2026-136-1" )?.Setup );
        Assert.AreEqual( 2, _upstream.MinutesCalls, "and once more for the late one" );
    }

    [TestMethod]
    public async Task HandedOutProposal_ThatCannotBeRead_LeavesTheRestOfTheMinutes() {
        PoytakirjaVaihtoehto Side() => new() {
            Nimi = "Tiina Elon ehdotus", Teksti = "from the minutes",
            Liite = new LiiteViite { Edktunnus = "EDK-1", Tekija = "Tiina Elo", Numero = 1, Maara = 1 },
        };
        _upstream.Minutes = new Poytakirja {
            Edktunnus = "EDK-2026-AK-1",
            Aanestykset = [
                new PoytakirjaAanestys { Valtiopaivavuosi = 2026, Istuntonumero = 136, Aanestysnumero = 1, Asettelu = "first", Jaa = new() { Nimi = "Mietintö" }, Ei = Side() },
                new PoytakirjaAanestys { Valtiopaivavuosi = 2026, Istuntonumero = 136, Aanestysnumero = 2, Asettelu = "second", Jaa = new() { Nimi = "Mietintö" }, Ei = Side() },
            ],
        };
        _upstream.Votes.AddRange( [Division( 1 ), Division( 2 )] );
        await Cycles( 2 );

        Assert.AreEqual( "from the minutes", _db.Queries.GetMinutes( "2026-136-1" )?.No?.Text );
        CollectionAssert.AreEqual( new[] { "EDK-1" }, _upstream.AttachmentsAsked, "once for both votes, and not again" );
    }

    private static Aanestys Division( int number ) => new() {
        Id = $"2026-136-{number}",
        Istuntopvm = "2026-12-18+02:00",
        Istuntovpvuosi = "2026", Istuntonumero = "136", Aanestysnumero = number.ToString(),
        Aanestystulos = new AanestysTulos { Jaa = 1, Yhteensa = 1 },
    };

    // Upstream's archive as a list the test can insert into. Only what the sync calls.
    private sealed class Upstream : IEduskuntaClient {
        public List<Aanestys> Votes { get; } = [];
        public List<int> StartIndexes { get; } = [];
        public Poytakirja? Minutes { get; set; }
        public int MinutesCalls { get; private set; }
        public List<string> AttachmentsAsked { get; } = [];

        public Task<VotePage> GetVotePageAsync( int fromVpYear, int startFromIndex, int maxResults, CancellationToken ct ) {
            StartIndexes.Add( startFromIndex );
            return Task.FromResult( new VotePage {
                Votes = Votes.Skip( startFromIndex ).Take( maxResults ).ToList(),
                TotalCount = Votes.Count,
                StartIndex = startFromIndex,
            } );
        }

        public Task<Poytakirja?> GetSessionMinutesAsync( int vpYear, int sessionNumber, CancellationToken ct ) {
            MinutesCalls++;
            return Task.FromResult( Minutes );
        }

        public Task<Valtiopaivaasia?> GetMatterAsync( string id, CancellationToken ct ) => throw new NotSupportedException();
        public Task<Mietinto?> GetCommitteeReportAsync( string matterId, string reportId, CancellationToken ct ) => throw new NotSupportedException();
        public Task<PoytakirjanLiite?> GetMinutesAttachmentAsync( string edktunnus, CancellationToken ct ) {
            AttachmentsAsked.Add( edktunnus );
            return Task.FromResult<PoytakirjanLiite?>( null );
        }
        public Task<IReadOnlyList<Mp>> GetMpsAsync( CancellationToken ct ) => throw new NotSupportedException();
        public Task<Mp?> GetMpAsync( int henkilonumero, CancellationToken ct ) => throw new NotSupportedException();
        public Task<Aanestys?> GetVoteAsync( string id, CancellationToken ct ) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aanestys>> GetVotesInSessionAsync( string id, CancellationToken ct ) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aanestys>> GetVotesForMatterAsync( string id, CancellationToken ct ) => throw new NotSupportedException();
        public Task<IReadOnlyList<Aanestys>> GetRecentVotesAsync( CancellationToken ct ) => throw new NotSupportedException();
    }
}
