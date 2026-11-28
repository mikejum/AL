using Xunit;

// ACE/OleDb is not safe to initialize from concurrent xUnit collections.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
