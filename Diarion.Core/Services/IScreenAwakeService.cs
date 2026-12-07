namespace Diarion.Services;

/// <summary>Keeps the screen from dimming and locking while something on it has to stay visible untouched.</summary>
public interface IScreenAwakeService
{
    void KeepAwake(bool keepAwake);
}
