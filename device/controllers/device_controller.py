from threading import RLock
from typing import Callable
from device.models.contracts import *
from device.commands.base import DeviceCommandExecutor
class DeviceController:
    def __init__(self, device, memory_driver, users_manager, schedule_manager, event_journal, state_lock: RLock):
        self.state_lock=state_lock; self.device=device; self.memory_driver=memory_driver; self.users_manager=users_manager; self.schedule_manager=schedule_manager; self.event_journal=event_journal
        self.current_command=None; self.command_executor_factories: dict[tuple[CommandType,DeviceState],Callable[[],DeviceCommandExecutor]]={}
        self.state=DeviceState.IDLE; self.cells_controller=None; self.cells_loading_controller=None; self.device_timer=None
        self.time_synchronized=False; self.notified_cells=set(); self.loading_required_notified=False
    def initialize(self): raise NotImplementedError
    def shutdown(self): raise NotImplementedError
    def command_execution(self,message:ClientMessage)->ClientAnswer: raise NotImplementedError
    def receive_physical_event(self,event:PhysicalEvent): raise NotImplementedError
    def on_timer_tick(self): raise NotImplementedError
    def install_schedule(self,schedule:Schedule)->CommandAnswerCode: raise NotImplementedError
    def finish_schedule(self,schedule_id:int)->CommandAnswerCode: raise NotImplementedError
    def start_loading(self,schedule_id:int)->CommandAnswerCode: raise NotImplementedError
    def complete_loading(self,schedule_id:int)->CommandAnswerCode: raise NotImplementedError
    def cancel_loading(self,schedule_id:int)->CommandAnswerCode: raise NotImplementedError
    def select_loading_cell(self,schedule_id:int,cell_id:int)->CommandAnswerCode: raise NotImplementedError
    def set_device_time(self,current_time): raise NotImplementedError
    def get_state(self)->DeviceStateInfo: raise NotImplementedError

    def create_command_executor(self, command_type): raise NotImplementedError
    def release_command(self): raise NotImplementedError
    def register_command_executor_factories(self): raise NotImplementedError
    def pushing_button_processing(self): raise NotImplementedError
    def _change_state(self, new_state: DeviceState): raise NotImplementedError
    def create_loading_controller(self): raise NotImplementedError
    def destroy_loading_controller(self): raise NotImplementedError
    def init_all_from_memory(self): raise NotImplementedError
    def save_runtime_state(self, events: list[DeviceEvent]): raise NotImplementedError
    def make_event(self, event_type: DeviceEventType, data): raise NotImplementedError
