namespace AlAmalBusiness.Application.Services.Interface.AiTeam
{
    // Hands an AiRun to the background worker (Api/AiTeam/AiTeamWorker),
    // which runs one at a time in its own scope. A run takes a minute or
    // two (web search, then Sonnet, then reviews), longer than a request
    // through the console proxy should wait; the console polls the run.
    public interface IAiRunQueue
    {
        void Enqueue(int runId);
    }
}
