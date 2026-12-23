using PropertyMaster.Application.Assistant;
using PropertyMaster.AssistantEvaluation;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The retrieval evaluation's metrics and in-memory store. Hand-made hits only, no Azure.</summary>
    public class RetrievalMetricsTests
    {
        private static readonly AcceptedSection LateEn = new("en/check-in-guide.md", "Late arrival");
        private static readonly AcceptedSection LateDe = new("de/check-in-anleitung.md", "Späte Anreise");

        private static EvalQuestion Answerable(string id, string language = "en") => new(id, language, "q " + id, new[] { LateEn, LateDe });
        private static EvalQuestion Unanswerable(string id, string language = "en") => new(id, language, "q " + id, Array.Empty<AcceptedSection>());

        private static RankedHit Right(double score) => new(LateEn.File, LateEn.Section, "en", score);
        private static RankedHit RightDe(double score) => new(LateDe.File, LateDe.Section, "de", score);
        private static RankedHit Wrong(double score, string section = "Times") => new("en/check-in-guide.md", section, "en", score);

        private static QuestionResult Result(EvalQuestion q, params RankedHit[] hits) => new(q, hits);

        // ----- Correctness of a hit -----

        [Fact]
        public void IsCorrect_AcceptsTheSectionInEitherLanguage()
        {
            var q = Answerable("a");
            Assert.True(RetrievalMetrics.IsCorrect(q, Right(0.8)));
            Assert.True(RetrievalMetrics.IsCorrect(q, RightDe(0.8)));
            Assert.False(RetrievalMetrics.IsCorrect(q, Wrong(0.8)));
        }

        [Fact]
        public void IsCorrect_RequiresTheSameFile()
        {
            var q = Answerable("a");
            Assert.False(RetrievalMetrics.IsCorrect(q, new RankedHit("en/house-rules.md", "Late arrival", "en", 0.9)));
        }

        [Fact]
        public void IsCorrect_IgnoresUnicodeFormAndPathSeparator()
        {
            var q = Answerable("a");
            var decomposed = "Spa\u0308te Anreise"; // a + combining diaeresis
            Assert.True(RetrievalMetrics.IsCorrect(q, new RankedHit("de\\check-in-anleitung.md", decomposed, "de", 0.9)));
        }

        [Fact]
        public void IsCorrect_IsFalseForAnUnanswerableQuestion() =>
            Assert.False(RetrievalMetrics.IsCorrect(Unanswerable("n"), Right(0.9)));

        // ----- Rank metrics -----

        [Fact]
        public void FirstCorrectRank_IsOneBasedAndLimitedToK()
        {
            var r = Result(Answerable("a"), Wrong(0.9), Wrong(0.85, "Luggage"), RightDe(0.8));
            Assert.Equal(3, RetrievalMetrics.FirstCorrectRank(r));
            Assert.Null(RetrievalMetrics.FirstCorrectRank(r, k: 2));
            Assert.Null(RetrievalMetrics.FirstCorrectRank(Result(Answerable("b"))));
        }

        [Fact]
        public void FirstCorrectRank_CountsOnlyTheTopFive()
        {
            var r = Result(Answerable("a"), Wrong(0.9), Wrong(0.89), Wrong(0.88), Wrong(0.87), Wrong(0.86), Right(0.85));
            Assert.Null(RetrievalMetrics.FirstCorrectRank(r));
        }

        [Fact]
        public void Rank_ComputesHitAt1HitAt5AndMrr()
        {
            var results = new[]
            {
                Result(Answerable("rank1"), Right(0.9), Wrong(0.8)),                     // 1
                Result(Answerable("rank2"), Wrong(0.9), RightDe(0.8)),                   // 1/2
                Result(Answerable("rank4"), Wrong(0.9), Wrong(0.8), Wrong(0.7), Right(0.6)), // 1/4
                Result(Answerable("miss"), Wrong(0.9))                                   // 0
            };

            var m = RetrievalMetrics.Rank(results);

            Assert.Equal(4, m.Questions);
            Assert.Equal(0.25, m.HitAt1, 10);
            Assert.Equal(0.75, m.HitAt5, 10);
            Assert.Equal((1 + 0.5 + 0.25 + 0) / 4, m.MeanReciprocalRank, 10);
        }

        [Fact]
        public void Rank_LeavesOutUnanswerableQuestions()
        {
            var results = new[] { Result(Answerable("a"), Right(0.9)), Result(Unanswerable("n"), Wrong(0.95)) };

            var m = RetrievalMetrics.Rank(results);

            Assert.Equal(1, m.Questions);
            Assert.Equal(1.0, m.HitAt1);
            Assert.Equal(1.0, m.MeanReciprocalRank);
        }

        [Fact]
        public void Rank_WithNoAnswerableQuestionsIsZero()
        {
            var m = RetrievalMetrics.Rank(new[] { Result(Unanswerable("n"), Wrong(0.9)) });
            Assert.Equal(new RankMetrics(0, 0, 0, 0), m);
        }

        [Fact]
        public void Rank_CanBeSplitByLanguage()
        {
            var results = new[]
            {
                Result(Answerable("en1", "en"), Right(0.9)),
                Result(Answerable("de1", "de"), Wrong(0.9), RightDe(0.8)),
                Result(Answerable("de2", "de"), Wrong(0.9))
            };

            var en = RetrievalMetrics.Rank(results.Where(r => r.Question.Language == "en"));
            var de = RetrievalMetrics.Rank(results.Where(r => r.Question.Language == "de"));

            Assert.Equal(1.0, en.HitAt1);
            Assert.Equal(2, de.Questions);
            Assert.Equal(0.0, de.HitAt1);
            Assert.Equal(0.5, de.HitAt5, 10);
            Assert.Equal(0.25, de.MeanReciprocalRank, 10);
        }

        // ----- Thresholds -----

        [Fact]
        public void KeepsCorrect_CountsAScoreExactlyAtTheThreshold()
        {
            var r = Result(Answerable("a"), Wrong(0.9), Right(0.7));
            Assert.True(RetrievalMetrics.KeepsCorrect(r, 0.70));
            Assert.False(RetrievalMetrics.KeepsCorrect(r, 0.71));
        }

        [Fact]
        public void ReturnsNothing_OnlyWhenEveryHitIsBelowTheThreshold()
        {
            var r = Result(Unanswerable("n"), Wrong(0.72), Wrong(0.6));
            Assert.False(RetrievalMetrics.ReturnsNothing(r, 0.72));
            Assert.True(RetrievalMetrics.ReturnsNothing(r, 0.73));
            Assert.True(RetrievalMetrics.ReturnsNothing(Result(Unanswerable("empty")), 0.5));
        }

        [Fact]
        public void AtThreshold_CountsKeptAndRejected()
        {
            var results = new[]
            {
                Result(Answerable("a1"), Right(0.80)),
                Result(Answerable("a2"), Wrong(0.90), Right(0.65)),
                Result(Unanswerable("n1"), Wrong(0.75)),
                Result(Unanswerable("n2"), Wrong(0.60))
            };

            var row = RetrievalMetrics.AtThreshold(results, 0.70);

            Assert.Equal(new ThresholdRow(0.70, 1, 2, 1, 2), row);
            Assert.Equal(50.0, row.KeptPercent);
            Assert.Equal(50.0, row.RejectedPercent);
        }

        [Fact]
        public void Sweep_Covers050To090InStepsOf001()
        {
            var sweep = RetrievalMetrics.Sweep(new[] { Result(Answerable("a"), Right(0.8)) });

            Assert.Equal(41, sweep.Count);
            Assert.Equal(0.50, sweep[0].MinScore);
            Assert.Equal(0.70, sweep[20].MinScore);
            Assert.Equal(0.90, sweep[^1].MinScore);
            Assert.Equal(1, sweep.Single(r => r.MinScore == 0.80).AnswerableKept);
            Assert.Equal(0, sweep.Single(r => r.MinScore == 0.81).AnswerableKept);
        }

        [Fact]
        public void Percent_OfNothingIsZero()
        {
            Assert.Equal(0.0, RetrievalMetrics.Percent(0, 0));
            Assert.Equal(0.0, new ThresholdRow(0.7, 0, 0, 0, 0).KeptPercent);
        }

        [Fact]
        public void Recommend_PicksTheBestSumAndTheLowerValueOnATie()
        {
            var sweep = new[]
            {
                new ThresholdRow(0.60, 10, 10, 2, 10),   // 120
                new ThresholdRow(0.61, 10, 10, 8, 10),   // 180
                new ThresholdRow(0.62, 9, 10, 9, 10),    // 180, tie: the lower value wins
                new ThresholdRow(0.63, 5, 10, 10, 10)    // 150
            };

            Assert.Equal(0.61, RetrievalMetrics.Recommend(sweep).MinScore);
        }

        [Fact]
        public void Recommend_OnAnEmptySweepThrows() =>
            Assert.Throws<ArgumentException>(() => RetrievalMetrics.Recommend(Array.Empty<ThresholdRow>()));

        // ----- Failure lists -----

        [Fact]
        public void FailureLists_SelectTheRightQuestions()
        {
            var results = new[]
            {
                Result(Answerable("first"), Right(0.85)),
                Result(Answerable("second"), Wrong(0.9), Right(0.66)),
                Result(Answerable("miss"), Wrong(0.9)),
                Result(Unanswerable("quiet"), Wrong(0.6)),
                Result(Unanswerable("loud"), Wrong(0.8))
            };

            Assert.Equal(new[] { "second", "miss" }, RetrievalMetrics.MissedAtRankOne(results).Select(r => r.Question.Id));
            Assert.Equal(new[] { "loud" }, RetrievalMetrics.FalseAnswers(results, 0.70).Select(r => r.Question.Id));
            Assert.Equal(new[] { "second", "miss" }, RetrievalMetrics.DroppedAnswers(results, 0.70).Select(r => r.Question.Id));
        }

        [Fact]
        public void Report_ListsDroppedAnswersAtTheRecommendedThreshold()
        {
            var results = new[]
            {
                Result(Answerable("strong"), Right(0.85)),
                Result(Answerable("weak"), Right(0.62)),
                Result(Unanswerable("n1"), Wrong(0.70)),
                Result(Unanswerable("n2"), Wrong(0.64))
            };

            var report = EvaluationReport.Build(results, "model", 1, 4, 5, 0.70, new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc));

            // 0.71 keeps 1/2 and rejects 2/2 (150); every lower value scores less, every higher one keeps the same or less
            Assert.Equal(0.71, report.Recommended.MinScore);
            Assert.Equal(new[] { "weak" }, report.DroppedAnswersAtRecommended);
            Assert.Empty(report.FalseAnswersAtRecommended);
            Assert.Contains("Answerable questions dropped at 0.71 (1)", report.ToMarkdown());
        }

        // ----- In-memory store -----

        private static float[] Vector(params float[] head)
        {
            var v = new float[DocumentOptions.EmbeddingDimensions];
            head.CopyTo(v, 0);
            return v;
        }

        private static DocumentChunk Chunk(string id, int property, string model, float[] embedding) => new()
        {
            DocumentId = id, PropertyId = property, EmbeddingModel = model, Embedding = embedding,
            DocumentTitle = "T", SectionHeading = "S " + id, Language = "en", Text = "text"
        };

        [Fact]
        public void AtlasCosineScore_MapsCosineToHalfOne()
        {
            Assert.Equal(1.0, InMemoryDocumentChunkStore.AtlasCosineScore(new[] { 1f, 0f }, new[] { 2f, 0f }), 10);
            Assert.Equal(0.5, InMemoryDocumentChunkStore.AtlasCosineScore(new[] { 1f, 0f }, new[] { 0f, 3f }), 10);
            Assert.Equal(0.0, InMemoryDocumentChunkStore.AtlasCosineScore(new[] { 1f, 0f }, new[] { -1f, 0f }), 10);
            Assert.Equal(0.5, InMemoryDocumentChunkStore.AtlasCosineScore(new[] { 0f, 0f }, new[] { 1f, 0f }), 10);
        }

        [Fact]
        public async Task SearchAsync_FiltersByPropertyAndModelAndSortsByScore()
        {
            var store = new InMemoryDocumentChunkStore();
            store.Add(Chunk("close", -1, "m", Vector(1, 0.1f)));
            store.Add(Chunk("far", -1, "m", Vector(0.2f, 1)));
            store.Add(Chunk("otherProperty", 7, "m", Vector(1, 0)));
            store.Add(Chunk("otherModel", -1, "old", Vector(1, 0)));

            var hits = await store.SearchAsync(Vector(1, 0), new[] { -1 }, "m", limit: 5, numCandidates: 100);

            Assert.Equal(new[] { "close", "far" }, hits.Select(h => h.DocumentId));
            Assert.True(hits[0].Score > hits[1].Score);
            Assert.Equal("S close", hits[0].Section);
        }

        [Fact]
        public async Task SearchAsync_ReturnsAtMostLimitHits()
        {
            var store = new InMemoryDocumentChunkStore();
            for (var i = 0; i < 8; i++) store.Add(Chunk("c" + i, -1, "m", Vector(1, i)));

            var hits = await store.SearchAsync(Vector(1, 0), new[] { -1 }, "m", limit: 5, numCandidates: 100);

            Assert.Equal(5, hits.Count);
            Assert.Equal("c0", hits[0].DocumentId);
        }

        [Fact]
        public async Task OnlySearchIsSupported()
        {
            var store = new InMemoryDocumentChunkStore();
            await Assert.ThrowsAsync<NotSupportedException>(() => store.ReplaceAsync(-1, "k", Array.Empty<DocumentChunk>()));
            await Assert.ThrowsAsync<NotSupportedException>(() => store.GetByKeyAsync(-1, "k"));
        }
    }
}
