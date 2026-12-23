from contextlib import AbstractContextManager
class MemoryDriver:
 def __init__(self,database_path:str): self.database_path=database_path
 def transaction(self)->AbstractContextManager: raise NotImplementedError
 def read_credentials(self): raise NotImplementedError
 def write_credentials(self,credentials): raise NotImplementedError
 def read_session_token(self): raise NotImplementedError
 def write_session_token(self,token_hash,expires_at): raise NotImplementedError
 def delete_session_token(self): raise NotImplementedError
 def read_schedule(self): raise NotImplementedError
 def write_schedule(self,schedule): raise NotImplementedError
 def delete_schedule(self): raise NotImplementedError
 def read_runtime_state(self): raise NotImplementedError
 def write_runtime_state(self,state): raise NotImplementedError
 def append_event(self,event): raise NotImplementedError
 def read_pending_events(self,limit): raise NotImplementedError
 def acknowledge_event(self,event_id): raise NotImplementedError
 def close(self): raise NotImplementedError
