from threading import Event, RLock
from device.commands.base import DeviceCommandExecutor
from device.models.contracts import ClientMessage, ClientAnswer
class LoginCommandExecutor(DeviceCommandExecutor):
 def __init__(self,users_manager,cell_count): self.users_manager=users_manager; self.cell_count=cell_count
 def execute(self,message:ClientMessage)->ClientAnswer: raise NotImplementedError
 def _login(self,token,expires_at)->ClientAnswer: raise NotImplementedError
 def _first_login(self,temporary_token)->ClientAnswer: raise NotImplementedError
class ChangePasswordCommandExecutor(DeviceCommandExecutor):
 def __init__(self,users_manager,cell_count,state_lock:RLock): self.users_manager=users_manager; self.cell_count=cell_count; self.state_lock=state_lock; self.hardware_accepted=Event(); self.awaiting_confirmation=False; self.confirmation_deadline=0.0; self.temporary_token=None; self.pending_credentials=None
 def execute(self,message): raise NotImplementedError
 def is_awaiting_confirmation(self)->bool: raise NotImplementedError
 def ack_hardware_accept(self): raise NotImplementedError
 def _change_password(self,token,new_password)->ClientAnswer: raise NotImplementedError
class _DeviceExecutor(DeviceCommandExecutor):
 def __init__(self,device): self.device=device
 def execute(self,message): raise NotImplementedError
class GetDeviceStateCommandExecutor(_DeviceExecutor): pass
class SetDeviceTimeCommandExecutor(_DeviceExecutor): pass
class SetScheduleCommandExecutor(_DeviceExecutor): pass
class FinishScheduleCommandExecutor(_DeviceExecutor): pass
class StartLoadingCommandExecutor(_DeviceExecutor): pass
class SelectLoadingCellCommandExecutor(_DeviceExecutor): pass
class CompleteLoadingCommandExecutor(_DeviceExecutor): pass
class CancelLoadingCommandExecutor(_DeviceExecutor): pass
class GetEventsCommandExecutor(DeviceCommandExecutor):
 def __init__(self,journal): self.journal=journal
 def execute(self,message): raise NotImplementedError
class AcknowledgeEventsCommandExecutor(DeviceCommandExecutor):
 def __init__(self,journal): self.journal=journal
 def execute(self,message): raise NotImplementedError
