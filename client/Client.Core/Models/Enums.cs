namespace Client.Core;

public enum CommandType
{
    Login,
    ChangePassword,
    GetDeviceState,
    SetSchedule,
    FinishSchedule,
    StartLoading,
    SetDeviceTime,
    SelectLoadingCell,
    CompleteLoading,
    CancelLoading,
    GetEvents,
    AcknowledgeEvents
}

public enum CommandAnswerCode
{
    Success,
    PasswordChangeRequired,
    InvalidCredentials,
    InvalidToken,
    ConfirmationTimeout,
    InvalidMode,
    InvalidData,
    CellOpen,
    Busy,
    Error
}

public enum DeviceState
{
    Idle,
    Execution,
    Loading,
    AwaitingLoading
}

public enum CellState
{
    Locked,
    Unlocked,
    Opened
}

public enum DeviceEventType
{
    CellUnlocked,
    CellOpened,
    CellClosed,
    CellLocked,
    IntakeDue,
    LoadingRequired,
    DeviceError
}

public enum ScheduleLifecycle
{
    Draft,
    Active,
    Finished,
    Replaced
}

public enum ActualIntakeStatus
{
    Unknown,
    Taken,
    NotTaken,
    Cancelled
}

public enum AccessEvidence
{
    AccessRegistered,
    NoOpeningRegistered,
    Unknown
}
