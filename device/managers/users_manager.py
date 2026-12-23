class UsersManager:
 def __init__(self,memory_driver): self.memory_driver=memory_driver; self.temporary_token_hash=None; self.temporary_token_expires_at=None
 def login(self,login:str,password:str): raise NotImplementedError
 def validate_session(self,token:str)->bool: raise NotImplementedError
 def validate_temporary_token(self,token:str)->bool: raise NotImplementedError
 def prepare_password(self,new_password:str)->dict: raise NotImplementedError
 def change_password(self,token:str,credentials:dict): raise NotImplementedError
 def ensure_factory_credentials(self): raise NotImplementedError
 def _hash_password(self,password:str,salt:bytes)->bytes: raise NotImplementedError
 def _create_session_token(self): raise NotImplementedError
 def _create_temporary_token(self)->str: raise NotImplementedError
 def _revoke_session_token(self): raise NotImplementedError
 def _revoke_temporary_token(self): raise NotImplementedError
