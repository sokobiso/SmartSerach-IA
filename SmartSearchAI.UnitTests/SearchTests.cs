using SmartSearchAI.Application;
using SmartSearchAI.Domain;
namespace SmartSearchAI.UnitTests;
public class SearchTests {
    [Fact]
    public void NormalizesAndFiltersUrls() {
        var results = SearchNormalizer.Normalize([
            new(0,"Low","https://example.com/#one","A","a",1),
            new(0,"High","https://example.com/#two","B","b",2),
            new(0,"Invalid","javascript:alert(1)","","a",9)],10);
        var item = Assert.Single(results);
        Assert.Equal("High",item.Title);
        Assert.Equal(1,item.Id);
    }
    [Fact]
    public void PromptBoundsSnippet() {
        var prompt = new PromptBuilder().Build("Question", [new(1,"Title","https://example.com",new string('x',2000),"test",1)]);
        Assert.Contains(new string('x',800),prompt);
        Assert.DoesNotContain(new string('x',801),prompt);
    }
}
