namespace A2dpSinkRouter.Bluetooth;

internal sealed class PlaybackOpenException : InvalidOperationException
{
    public string Status { get; }
    public bool CanRetry { get; }
    public PlaybackOpenException(string status, Exception? extendedError, string state)
        : base($"蓝牙连接失败：{status}; State={state}; ExtendedError=" +
            (extendedError is null ? "<none>" : $"0x{extendedError.HResult:X8} {extendedError.Message}"), extendedError)
    {
        Status = status;
        // UnknownFailure is a result, not an HRESULT. Never report the wrapper's
        // default InvalidOperationException code as the native Bluetooth error.
        if (extendedError is not null) HResult = extendedError.HResult;
        CanRetry = status == "RequestTimedOut" ||
            (status == "UnknownFailure" && (extendedError is null || IsTransientHResult(extendedError.HResult)));
    }

    internal static bool IsTransientHResult(int hresult) => hresult is
        unchecked((int)0x80004005) or // E_FAIL: no more specific cause
        unchecked((int)0x80070015) or // ERROR_NOT_READY
        unchecked((int)0x8007001F) or // ERROR_GEN_FAILURE
        unchecked((int)0x80070079) or // ERROR_SEM_TIMEOUT
        unchecked((int)0x800700AA) or // ERROR_BUSY
        unchecked((int)0x80070102) or // WAIT_TIMEOUT
        unchecked((int)0x8007048F) or // ERROR_DEVICE_NOT_CONNECTED
        unchecked((int)0x80070490) or // ERROR_NOT_FOUND
        unchecked((int)0x800705B4) or // ERROR_TIMEOUT
        unchecked((int)0x8000000E);   // E_ILLEGAL_METHOD_CALL during transport teardown
}
