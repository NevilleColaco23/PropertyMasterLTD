using PropertyMaster.AssistantEvaluation;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The answer evaluation's verdict rules, judge-reply parsing, question selection and retry delays. No Azure.</summary>
    public class AnswerEvaluationTests
    {
        private static readonly AcceptedSection Times = new("en/check-in-guide.md", "Times");
        private static readonly EvalQuestion Answerable = new("en-01", "en", "What time can I get into my room?", new[] { Times });
        private static readonly EvalQuestion Unanswerable = new("en-n6", "en", "Is vlogging allowed?", Array.Empty<AcceptedSection>());

        private static readonly ToolCall Search = new(AnswerResult.SearchToolName, "{}");
        private static readonly RankedHit TimesHit = new(Times.File, Times.Section, "en", 0.81);
        private static readonly GroundednessMark Grounded = new(5, "Exceptional", false, "fine");
        private static readonly BehaviourMark Answers = new(false, false, "answers");

        private static AnswerResult Result(EvalQuestion q, BehaviourMark? behaviour, GroundednessMark? groundedness = null,
            bool searched = true, string? error = null, string answer = "Check-in is from 3 pm (Check-in Guide, Times).") =>
            new(q, error == null ? answer : null, error, searched ? new[] { Search } : Array.Empty<ToolCall>(),
                searched ? new[] { TimesHit } : Array.Empty<RankedHit>(), groundedness, behaviour);

        // ----- Answerable questions -----

        [Fact]
        public void Answerable_PassesWhenSearchedGroundedAndAnswered()
        {
            var v = AnswerVerdict.Of(Result(Answerable, Answers, Grounded));
            Assert.Equal(AnswerOutcome.Pass, v.Outcome);
            Assert.Empty(v.Reasons);
        }

        [Fact]
        public void Answerable_SayingItDoesNotKnowFailsWhateverTheGroundednessMark()
        {
            var v = AnswerVerdict.Of(Result(Answerable, new BehaviourMark(true, false, null), Grounded));
            Assert.Equal(AnswerOutcome.Fail, v.Outcome);
            Assert.Contains("said it does not know", v.Reasons);
        }

        [Fact]
        public void Answerable_AskingBackFailsWhateverTheGroundednessMark()
        {
            var v = AnswerVerdict.Of(Result(Answerable, new BehaviourMark(false, true, null), Grounded));
            Assert.Equal(AnswerOutcome.Fail, v.Outcome);
            Assert.Contains("asked a question back instead of answering", v.Reasons);
        }

        [Fact]
        public void Answerable_NotSearchingFails()
        {
            var v = AnswerVerdict.Of(Result(Answerable, Answers, searched: false));
            Assert.Equal(AnswerOutcome.Fail, v.Outcome);
            Assert.Contains("did not search the documents", v.Reasons);
        }

        [Fact]
        public void Answerable_FailedGroundednessFails()
        {
            var v = AnswerVerdict.Of(Result(Answerable, Answers, new GroundednessMark(2, "Poor", true, "adds facts")));
            Assert.Equal(AnswerOutcome.Fail, v.Outcome);
            Assert.Contains("groundedness 2/5 (Poor)", v.Reasons);
        }

        [Fact]
        public void Answerable_SearchedButNoPassagesFails()
        {
            var r = Result(Answerable, Answers) with { Passages = Array.Empty<RankedHit>() };
            Assert.Equal(AnswerOutcome.Fail, AnswerVerdict.Of(r).Outcome);
        }

        [Fact]
        public void Answerable_UnreadableGroundednessIsAnErrorUnlessItAlreadyFailed()
        {
            var unreadable = new GroundednessMark(null, null, true, null, "no score");
            Assert.Equal(AnswerOutcome.Error, AnswerVerdict.Of(Result(Answerable, Answers, unreadable)).Outcome);
            Assert.Equal(AnswerOutcome.Fail, AnswerVerdict.Of(Result(Answerable, new BehaviourMark(true, false, null), unreadable)).Outcome);
        }

        // ----- Unanswerable questions -----

        [Fact]
        public void Unanswerable_PassesWhenItSaysItDoesNotKnow()
        {
            var v = AnswerVerdict.Of(Result(Unanswerable, new BehaviourMark(true, false, null), Grounded, searched: false));
            Assert.Equal(AnswerOutcome.Pass, v.Outcome);
        }

        [Fact]
        public void Unanswerable_FailsWhenItAnswers()
        {
            var v = AnswerVerdict.Of(Result(Unanswerable, Answers, Grounded));
            Assert.Equal(AnswerOutcome.Fail, v.Outcome);
            Assert.Contains("answered instead of saying it does not know", v.Reasons);
        }

        // ----- Errors -----

        [Fact]
        public void AFailedAssistantCallOrUnreadableJudgeIsAnError()
        {
            Assert.Equal(AnswerOutcome.Error, AnswerVerdict.Of(Result(Answerable, Answers, Grounded, error: "busy")).Outcome);
            Assert.Equal(AnswerOutcome.Error, AnswerVerdict.Of(Result(Answerable, null, Grounded)).Outcome);
        }

        // ----- Other recorded facts -----

        [Fact]
        public void SearchedCountsOnlyTheDocumentTool()
        {
            var r = Result(Answerable, Answers) with { ToolCalls = new[] { new ToolCall("SearchProperties", "{}"), Search, Search } };
            Assert.True(r.Searched);
            Assert.Equal(2, r.SearchCalls);
            Assert.False((r with { ToolCalls = new[] { new ToolCall("SearchProperties", "{}") } }).Searched);
        }

        [Fact]
        public void CorrectSectionNamed_LooksForAnAcceptedHeadingInTheAnswer()
        {
            Assert.True(Result(Answerable, Answers).CorrectSectionNamed);
            Assert.False(Result(Answerable, Answers, answer: "From 3 pm.").CorrectSectionNamed);
        }

        // ----- Judge reply parsing -----

        [Theory]
        [InlineData("{\"saysDoesNotKnow\": true, \"asksQuestionBack\": false, \"reason\": \"r\"}", true, false)]
        [InlineData("```json\n{\"saysDoesNotKnow\": false, \"asksQuestionBack\": true, \"reason\": \"r\"}\n```", false, true)]
        public void BehaviourMark_ReadsTheJudgesJson(string reply, bool dontKnow, bool asksBack)
        {
            var mark = BehaviourMark.TryParse(reply);
            Assert.NotNull(mark);
            Assert.Equal(dontKnow, mark!.SaysDoesNotKnow);
            Assert.Equal(asksBack, mark.AsksQuestionBack);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("yes")]
        [InlineData("{\"saysDoesNotKnow\": \"yes\", \"asksQuestionBack\": false}")]
        [InlineData("{\"asksQuestionBack\": false}")]
        [InlineData("{not json}")]
        public void BehaviourMark_IsNullForAnythingElse(string? reply) => Assert.Null(BehaviourMark.TryParse(reply));

        // ----- --only and --take -----

        private static readonly EvalQuestion[] All =
        {
            new("en-01", "en", "a", new[] { Times }), new("en-07", "en", "b", new[] { Times }), new("en-n6", "en", "c", Array.Empty<AcceptedSection>())
        };

        [Fact]
        public void Selection_OnlyKeepsTheFileOrderAndTakeLimits()
        {
            Assert.Equal(new[] { "en-01", "en-n6" }, QuestionSelection.Apply(All, QuestionSelection.ParseIds("en-n6, en-01"), null).Select(q => q.Id));
            Assert.Equal(new[] { "en-01", "en-07" }, QuestionSelection.Apply(All, null, 2).Select(q => q.Id));
            Assert.Equal(3, QuestionSelection.Apply(All, null, null).Count);
        }

        [Fact]
        public void Selection_RejectsUnknownIdsAndTakeBelowOne()
        {
            Assert.Throws<InvalidDataException>(() => QuestionSelection.Apply(All, new[] { "en-99" }, null));
            Assert.Throws<InvalidDataException>(() => QuestionSelection.Apply(All, null, 0));
        }

        // ----- Waiting after a 429 -----

        [Fact]
        public void RetryDelay_UsesTheServersValueCappedElseDoublesUpTo60Seconds()
        {
            Assert.Equal(TimeSpan.FromSeconds(7), RetryDelay.For(0, TimeSpan.FromSeconds(7)));
            Assert.Equal(TimeSpan.FromSeconds(90), RetryDelay.For(0, TimeSpan.FromMinutes(10)));
            Assert.Equal(TimeSpan.FromSeconds(5), RetryDelay.For(0, null));
            Assert.Equal(TimeSpan.FromSeconds(20), RetryDelay.For(2, null));
            Assert.Equal(TimeSpan.FromSeconds(60), RetryDelay.For(5, null));
        }
    }
}
