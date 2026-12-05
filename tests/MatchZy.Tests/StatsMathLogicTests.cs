using MatchZy;
using Xunit;

namespace MatchZy.Tests
{
    public class StatsMathLogicTests
    {
        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(1500, 20, 75)]
        [InlineData(1000, 3, 333.3)]
        public void AdrIsDamagePerRoundWithOneDecimal(int damage, int rounds, double expected)
        {
            Assert.Equal(expected, StatsMathLogic.Adr(damage, rounds));
        }

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(5, 0, 0)]
        [InlineData(1, 3, 33.3)]
        [InlineData(20, 20, 100)]
        public void PercentIsZeroWithoutAWhole(int part, int whole, double expected)
        {
            Assert.Equal(expected, StatsMathLogic.Percent(part, whole));
        }

        [Fact]
        public void RatingOfNoRoundsIsTheConstantTerm()
        {
            Assert.Equal(0.16, StatsMathLogic.Rating(0, 0, 0, 0, 0, 0, 0, 0));
        }

        [Fact]
        public void RatingIsClampedToThree()
        {
            Assert.Equal(3.0, StatsMathLogic.Rating(50, 0, 5000, 100, 0, 0, 10, 10));
        }

        [Fact]
        public void RatingOfAnAverageGameIsAboutOne()
        {
            // 20 rounds: 14 kills, 14 deaths, 1500 damage, 70 % KAST, one 3k.
            double rating = StatsMathLogic.Rating(14, 14, 1500, 70, 1, 0, 0, 20);
            Assert.InRange(rating, 0.8, 1.2);
        }

        [Theory]
        [InlineData(0, 24, true)]
        [InlineData(12, 24, true)]
        [InlineData(1, 24, false)]
        [InlineData(24, 24, false)] // first overtime round
        [InlineData(8, 16, true)]
        [InlineData(0, 0, true)]
        [InlineData(3, 0, false)]
        public void PistolRoundIsTheFirstRoundOfARegulationHalf(int roundsPlayed, int maxRounds, bool expected)
        {
            Assert.Equal(expected, StatsMathLogic.IsPistolRound(roundsPlayed, maxRounds));
        }

        [Theory]
        [InlineData(4000, 5, false, "eco")]
        [InlineData(7499, 5, false, "eco")]
        [InlineData(7500, 5, false, "force")]
        [InlineData(18499, 5, false, "force")]
        [InlineData(18500, 5, false, "full")]
        [InlineData(25000, 5, true, "pistol")]
        [InlineData(3700, 1, false, "full")]
        public void BuyTypeFollowsTheAveragePerPlayer(int value, int players, bool pistol, string expected)
        {
            Assert.Equal(expected, StatsMathLogic.BuyType(value, players, pistol));
        }

        [Fact]
        public void BuyTypeOfAnEmptyTeamIsNull()
        {
            Assert.Null(StatsMathLogic.BuyType(0, 0, false));
        }

        [Theory]
        [InlineData(27, 100, 27)]
        [InlineData(448, 100, 100)]
        [InlineData(50, 12, 12)]
        [InlineData(0, 100, 0)]
        [InlineData(30, 0, 0)]
        public void EffectiveDamageIsCappedAtTheHealthLeft(int reported, int health, int expected)
        {
            Assert.Equal(expected, StatsMathLogic.EffectiveDamage(reported, health));
        }
    }
}
