namespace A2dpSinkRouter.Bluetooth;

internal sealed class PlaybackOpenException : InvalidOperationException
{
    public bool CanRetry { get; }
    public PlaybackOpenException(string status, Exception? extendedError, string state)
        : base($"蓝牙连接失败：{status}; State={state}; ExtendedError=" +
            (extendedError is null ? "<none>" : $"0x{extendedError.HResult:X8} {extendedError.Message}"), extendedError)
    {
        // UnknownFailure is a result, not an HRESULT. Never report the wrapper's
        // default InvalidOperationException code as the native Bluetooth error.
        if (extendedError is not null) HResult = extendedError.HResult;
        CanRetry = status == "UnknownFailure" && (extendedError is null || extendedError.HResult is
            unchecked((int)0x80004005) or // E_FAIL: no more specific cause
            unchecked((int)0x80070015) or // ERROR_NOT_READY
            unchecked((int)0x800700AA) or // ERROR_BUSY
            unchecked((int)0x8007048F)); // ERROR_DEVICE_NOT_CONNECTED
    }
}
