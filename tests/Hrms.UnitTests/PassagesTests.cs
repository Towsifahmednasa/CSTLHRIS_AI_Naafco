using Hrms.Knowledge;

namespace Hrms.UnitTests;

public class PassagesTests
{
    [Fact]
    public void No_word_is_lost_and_no_passage_is_too_long()
    {
        var words = Enumerable.Range(1, 3000).Select(i => "w" + i).ToList();
        var page = string.Join(' ', words.Take(1500)) + "\n\n" + string.Join('\n', words.Skip(1500).Chunk(20).Select(c => string.Join(' ', c)));
        var passages = Passages.Split(page).ToList();
        Assert.All(passages, p => Assert.InRange(p.Length, 1, Passages.MaxLength));
        Assert.Equal(words, passages.SelectMany(p => p.Split(' ', '\n')).Distinct());
        Assert.Empty(Passages.Split(" \n \n"));
    }

    [Fact]
    public void Words_find_the_right_passage_and_a_stranger_finds_none()
    {
        static SearchPassage P(string text) => new(Guid.NewGuid(), "Handbook", text, default);
        var (leave, travel) = (P("Annual leave is 18 days."), P("ভ্রমণ ভাতা প্রতিদিন ৫০০ টাকা"));
        Assert.Equal([leave], Passages.Find([leave, travel], "How many days of annual leave?", default, 6));
        Assert.Equal([travel], Passages.Find([leave, travel], "ভ্রমণ ভাতা কত?", default, 6));
        Assert.Empty(Passages.Find([leave, travel], "zorbing", default, 6));
        Assert.Empty(Passages.Find([], "leave", default, 6));
    }

    [Fact]
    public void What_a_vector_database_found_counts_like_the_own_comparison()
    {
        static SearchPassage P(string text, float[] vector) => new(Guid.NewGuid(), "Handbook", text, vector);
        SearchPassage[] all = [P("Eighteen days off each year", [1, 0]), P("Travel is paid", [0, 1]), P("Rest after a birth", [0.8f, 0.6f])];
        float[] query = [1, 0];
        var own = Passages.Find(all, "ছুটি", query, 6);
        Assert.Equal([all[0], all[2]], own);
        Assert.Equal(own, Passages.Find(all, "ছুটি", query, 6, [all[0].Id, all[2].Id]));
        Assert.Empty(Passages.Find(all, "ছুটি", query, 6, []));
        Assert.Equal([all[1]], Passages.Find(all, "travel", query, 6, [Guid.NewGuid()]));
    }
}
