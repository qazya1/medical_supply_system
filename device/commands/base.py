from abc import ABC, abstractmethod

from device.models.contracts import ClientAnswer, ClientMessage


class DeviceCommandExecutor(ABC):
    @abstractmethod
    def execute(self, message: ClientMessage) -> ClientAnswer:
        raise NotImplementedError
