using System.Reflection;

namespace Owlery.Maui.Scheduler.Tests;

/// <summary>
/// A view handler that does nothing but remember which commands the view sent it.
/// </summary>
/// <remarks>
/// The test host gives views no handler, and <see cref="GraphicsView.Invalidate"/> is a command to the
/// handler — so without one a repaint request leaves no trace. Attaching this makes it countable.
/// Built as a proxy, like <see cref="RecordingCanvas"/>, so it answers every other member with a default.
/// </remarks>
internal class RecordingHandler : DispatchProxy
{
    public List<string> Commands { get; } = [];

    public static RecordingHandler AttachTo(View view)
    {
        var handler = Create<IViewHandler, RecordingHandler>();
        view.Handler = handler;
        return (RecordingHandler)(object)handler;
    }

    public int Count(string command) => Commands.Count(c => c == command);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IElementHandler.Invoke) && args is [string command, ..])
            Commands.Add(command);

        if (targetMethod is null || targetMethod.ReturnType == typeof(void))
            return null;

        return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }
}
