from device.models.contracts import DeviceEvent
class EventJournal:
 def __init__(self,memory_driver): self.memory_driver=memory_driver
 def register_event(self,event:DeviceEvent)->int: raise NotImplementedError
 def get_pending_events(self,limit:int): raise NotImplementedError
 def acknowledge_events(self,event_ids:list[int]): raise NotImplementedError
