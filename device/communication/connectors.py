from abc import ABC, abstractmethod
from device.models.contracts import ClientMessage,ClientAnswer
class ClientConnector(ABC):
 def __init__(self,message_processor): self.message_processor=message_processor
 @abstractmethod
 def message_process_session(self,request): raise NotImplementedError
class HTTPClientConnector(ClientConnector):
 def message_process_session(self,request): raise NotImplementedError
 def parse_message(self,request)->ClientMessage: raise NotImplementedError
 def make_response(self,answer:ClientAnswer): raise NotImplementedError
class CommandMessageProcessor:
 def __init__(self,device,users_manager): self.device=device; self.users_manager=users_manager
 def process_message(self,message:ClientMessage)->ClientAnswer: raise NotImplementedError
 def check_authorization(self,session_token:str)->bool: raise NotImplementedError
