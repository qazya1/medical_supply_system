from device.models.contracts import Schedule
class ScheduleManager:
    def __init__(self,memory_driver,cell_count:int): self.memory_driver=memory_driver; self.cell_count=cell_count; self.schedule=None
    def get_schedule(self)->Schedule|None: raise NotImplementedError
    def set_schedule(self,schedule:Schedule): raise NotImplementedError
    def finish_schedule(self,schedule_id:int): raise NotImplementedError
    def validate_schedule(self,schedule:Schedule)->bool: raise NotImplementedError
    def restore_schedule(self): raise NotImplementedError
    def get_due_entries(self,current_time): raise NotImplementedError
