using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class SearchWordsTests
{
    [Test]
    public async Task Tokenize_MixedText_SplitsCaseAndPunctuationAndDropsFiller()
    {
        // Act
        var words = SearchWords.Tokenize("getUserNames-from_the_db");

        // Assert
        await Assert.That(words).IsEquivalentTo(["get", "user", "name", "db"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_AccentedLatin_MatchesTheUnaccentedWord()
    {
        // Act
        var words = SearchWords.Tokenize("Café NAÏVE résumé");

        // Assert
        await Assert.That(words).IsEquivalentTo(["cafe", "naive", "resume"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_DecomposedAccents_MatchTheComposedForm()
    {
        // Act
        var words = SearchWords.Tokenize("cafe\u0301");

        // Assert
        await Assert.That(words).IsEquivalentTo(["cafe"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_Devanagari_KeepsVowelSignsInTheWord()
    {
        // Act
        var words = SearchWords.Tokenize("हिन्दी भाषा");

        // Assert
        await Assert.That(words).IsEquivalentTo(["हिन्दी", "भाषा"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_Cyrillic_LowerCasesAndFoldsTheShortI()
    {
        // Act
        var words = SearchWords.Tokenize("Мой ФАЙЛ");

        // Assert
        await Assert.That(words).IsEquivalentTo(["мои", "фаил"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_Chinese_MatchesPairsOfCharacters()
    {
        // Act
        var words = SearchWords.Tokenize("查询新闻");

        // Assert
        await Assert.That(words).IsEquivalentTo(["查询", "询新", "新闻"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_Thai_KeepsMarksWithTheirLetters()
    {
        // Act
        var words = SearchWords.Tokenize("ที่");

        // Assert
        await Assert.That(words).IsEquivalentTo(["ที่"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_CharactersOutsideTheBasicPlane_StayWhole()
    {
        // Act
        var words = SearchWords.Tokenize("𠀀𠀁 plan🙂ning 𝐀𝐁");

        // Assert
        await Assert.That(words).IsEquivalentTo(["𠀀𠀁", "plan", "ning", "𝐀𝐁"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_CustomStopWords_LeavesOnlyThoseOut()
    {
        // Act
        var words = SearchWords.Tokenize("the tool for files", new HashSet<string>(StringComparer.Ordinal) { "tool" });

        // Assert
        await Assert.That(words).IsEquivalentTo(["the", "for", "file"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Tokenize_TurkishCapitalDottedI_MatchesTheLowerCaseWord()
    {
        // Act
        var upper = SearchWords.Tokenize("İstanbul");
        var lower = SearchWords.Tokenize("istanbul");

        // Assert
        await Assert.That(upper).IsEquivalentTo(lower, CollectionOrdering.Matching);
    }
}
