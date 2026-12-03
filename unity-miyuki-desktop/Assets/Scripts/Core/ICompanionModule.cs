namespace JoyfulPascal.Desktop.Core
{
    /// <summary>
    /// Lifecycle contract for modular subsystems managed by the Desktop Companion host.
    /// </summary>
    public interface ICompanionModule
    {
        /// <summary>
        /// Unique identifier for diagnostics and module lookup.
        /// </summary>
        string ModuleId { get; }

        /// <summary>
        /// Initializes the module with shared services from the companion context.
        /// </summary>
        void Initialize(CompanionContext context);

        /// <summary>
        /// Advances module logic by one frame.
        /// </summary>
        void Tick(float deltaTime);

        /// <summary>
        /// Releases subscriptions, handles, and native resources cleanly.
        /// </summary>
        void Shutdown();
    }
}
