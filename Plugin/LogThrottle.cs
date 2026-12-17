namespace DressUpWFriends.Plugin;

// Deja pasar un mensaje por intervalo (para errores que se repiten cada cuadro: el log también se
// escribe en el disco) y cuenta cuántos se callaron entre medio.
public sealed class LogThrottle(TimeSpan interval)
{
    private DateTime next = DateTime.MinValue;
    private int skipped;

    public bool ShouldLog(DateTime now, out int skippedBefore)
    {
        if (now < next)
        {
            skipped++;
            skippedBefore = 0;
            return false;
        }
        next = now + interval;
        skippedBefore = skipped;
        skipped = 0;
        return true;
    }
}
