namespace JoyfulPascal.Desktop.Storage
{
    /// <summary>
    /// Abstraction over local symmetric/DPAPI encryption for companion data at rest.
    /// </summary>
    public interface ICryptoProvider
    {
        byte[] Protect(byte[] plaintext);
        byte[] Unprotect(byte[] protectedPayload);
    }
}
