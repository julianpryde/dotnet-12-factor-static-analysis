namespace Seeded.Web.Hosting;

public static class PidFile
{
    public static void Write() =>
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "seeded.pid"), Environment.ProcessId.ToString()); // SEED: TF0801
}
