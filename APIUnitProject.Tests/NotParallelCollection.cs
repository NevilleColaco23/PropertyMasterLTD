namespace APIUnitProject.Tests
{
    /// <summary>
    /// For tests that measure time. xUnit runs them one by one after all parallel tests are done. Next to those, a test
    /// can wait many seconds for a free thread while its clock runs, and then fail although the code was fast.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class NotParallelCollection
    {
        public const string Name = "Not parallel";
    }
}
