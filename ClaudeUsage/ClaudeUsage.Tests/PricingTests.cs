using ClaudeUsage.ExtensionApp;
using Xunit;

namespace ClaudeUsage.Tests;

// Uses the built-in prices: the tests never download or load the cached lists.
public sealed class PricingTests
{
    [Fact]
    public void Claude_cost_adds_every_token_kind() => // Sonnet 5.6: 2 in, 10 out, 2.50 / 4 write, 0.10 read
        Assert.Equal((1000 * 2 + 2000 * 10 + 3000 * 2.5 + 4000 * 4 + 5000 * 0.1) / 1e6,
            Pricing.Cost("claude-sonnet-5-6", 1000, 2000, 3000, 4000, 5000), 12);

    [Fact]
    public void Dated_and_extended_model_ids_use_the_closest_price()
    {
        Assert.Equal(15, Pricing.Cost("claude-opus-4-1-20250805", 1_000_000, 0, 0, 0, 0), 9);
        Assert.Equal(15, Pricing.Cost("claude-opus-4-1-extra", 1_000_000, 0, 0, 0, 0), 9);
    }

    [Fact]
    public void Long_prompts_use_the_long_price()
    {
        Assert.Equal(100_000 * 0.10 / 1e6, Pricing.Cost("claude-haiku-5-5", 100_000, 0, 0, 0, 0), 12);
        Assert.Equal(100_001 * 0.50 / 1e6, Pricing.Cost("claude-haiku-5-5", 100_001, 0, 0, 0, 0), 12);
        Assert.Equal(272_000 * 2 / 1e6, OpenAiPricing.Cost("gpt-6-sol", 272_000, 0, 0, 0), 12);
        Assert.Equal(272_001 * 4 / 1e6, OpenAiPricing.Cost("gpt-6-sol", 272_001, 0, 0, 0), 12);
    }

    [Fact]
    public void Unknown_models_cost_nothing()
    {
        Assert.Equal(0, Pricing.Cost("some-model", 1000, 1000, 0, 0, 0));
        Assert.Equal(0, OpenAiPricing.Cost("some-model", 1000, 1000, 0, 0));
        Assert.Equal(0, OpenAiPricing.Cost("", 1000, 1000, 0, 0));
    }

    [Fact]
    public void Reads_the_table_of_the_claude_pricing_page()
    {
        var map = Pricing.Parse("""
            # Pricing
            ## Model pricing
            | Model | Input | 5m writes | 1h writes | Reads | Output |
            |---|---|---|---|---|---|
            | Claude Test 9.1 | $1,000 / MTok | $2.50 / MTok | $4 / MTok | $0.10 / MTok | $10 / MTok |
            | Claude Test 9.1 (for prompts over 100,000 tokens) | $2 | $3 | $5 | $0.20 | $20 |
            | Claude Broken 1 | n/a | $3 | $5 | $0.20 | $20 |
            ## Batch pricing
            | Claude Other 1 | $1 | $1 | $1 | $1 | $1 |
            """);
        Assert.Equal(["test-9-1", "test-9-1:long"], map.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new ModelPrice(1000, 2.5, 4, 0.1, 10), map["test-9-1"]);
    }

    [Fact]
    public void Reads_only_openai_models_from_the_public_list()
    {
        var map = OpenAiPricing.Parse("""
            {"sample_spec":{"litellm_provider":"one of the providers"},
             "gpt-test":{"litellm_provider":"openai","input_cost_per_token":2e-06,"output_cost_per_token":1e-05,"cache_read_input_token_cost":2e-07,
                         "input_cost_per_token_above_272k_tokens":4e-06,"output_cost_per_token_above_272k_tokens":1.5e-05},
             "azure/gpt-test":{"litellm_provider":"azure","input_cost_per_token":1,"output_cost_per_token":1},
             "image-test":{"litellm_provider":"openai"}}
            """);
        Assert.Equal(["gpt-test", "gpt-test:long"], map.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((2d, 10d, 0.2), (Math.Round(map["gpt-test"].In, 9), Math.Round(map["gpt-test"].Out, 9), Math.Round(map["gpt-test"].Read, 9)));
        Assert.Equal(4, map["gpt-test:long"].In, 9);
    }
}
