namespace Reef.Core.Messaging.Models;

// A message is confirmed to the broker after StoreAsync returns
public sealed record MessageReceiver(Action Ready, Func<CancellationToken, Task<bool>> HasRoomAsync, Func<BrokerMessage, CancellationToken, Task> StoreAsync);
