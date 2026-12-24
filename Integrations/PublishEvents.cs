using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MatchZy
{
    public partial class MatchZy
    {
        // Single HttpClient instance - avoids socket exhaustion from per-request allocation.
        // HttpClient is thread-safe and designed to be long-lived. 60 s: a slow receiver (e.g. a
        // panel writing a big map_result) timed out at 10 s and the event was lost.
        private static readonly HttpClient _sharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 16 * 1024 * 1024 };

        // Where an event goes, taken when the event is created. Events sent after the match was
        // reset (series_end, match_cancelled) must still reach that match's URL, not the next one's.
        public sealed record RemoteLogTarget(string Url, string HeaderKey, string HeaderValue, string AuthKey, string AuthValue);

        // One per published event (every hurt and kill with a URL set): the last one is handed
        // out again while the five settings are unchanged. Game thread only.
        private RemoteLogTarget? _lastRemoteLogTarget;

        public RemoteLogTarget CurrentRemoteLogTarget()
        {
            var last = _lastRemoteLogTarget;
            if (last != null
                && ReferenceEquals(last.Url, matchConfig.RemoteLogURL) && ReferenceEquals(last.HeaderKey, matchConfig.RemoteLogHeaderKey)
                && ReferenceEquals(last.HeaderValue, matchConfig.RemoteLogHeaderValue) && ReferenceEquals(last.AuthKey, matchConfig.RemoteLogAuthKey)
                && ReferenceEquals(last.AuthValue, matchConfig.RemoteLogAuthValue))
                return last;
            return _lastRemoteLogTarget = new(
                matchConfig.RemoteLogURL, matchConfig.RemoteLogHeaderKey, matchConfig.RemoteLogHeaderValue,
                matchConfig.RemoteLogAuthKey, matchConfig.RemoteLogAuthValue);
        }

        // Every event goes through ONE queue with ONE sender, so a receiver gets them in the order
        // they happened (each event used to be its own Task.Run, and round_end / map_result or
        // paused / unpaused could arrive swapped). Events are queued when they are created, which is
        // on the game thread for everything except the few that need a database or upload result
        // first (series_start, demo_upload_ended).
        private sealed record QueuedEvent(MatchZyEvent Event, RemoteLogTarget Target, long MatchId, TaskCompletionSource Sent, long EnqueuedMs);

        // A live event that waited this long is no use to a scorebot any more, and every one of
        // them still sent holds back the match events queued behind it (round_end, map_result).
        // A receiver that answers slowly but successfully never trips the failure backoff, so this
        // is what keeps the wait for a match event bounded.
        private const long MaxLiveEventAgeMs = 10_000;
        private int _liveEventsDroppedStale;
        private long _lastStaleDropLogMs;

        private readonly System.Threading.Channels.Channel<QueuedEvent> _eventQueue =
            System.Threading.Channels.Channel.CreateUnbounded<QueuedEvent>(new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });
        private int _eventSenderStarted;

        // The queue itself has no bound, and the failure backoff below only helps against a receiver
        // that fails: one that answers slowly but successfully lets live events pile up for as long
        // as the match runs. Past this many waiting events the high-volume live ones are dropped at
        // the door; match events are always queued.
        private const int MaxQueuedEventsBeforeLiveDrop = 2000;
        // Events written and not yet taken by the sender. Counted here because the channel cannot
        // say: an unbounded single-reader channel throws NotSupportedException from Reader.Count.
        private int _eventQueueDepth;
        private int _liveEventsDroppedQueueFull;
        // Last line of defence for memory: a receiver that is down for hours while match events
        // keep coming. Past this many waiting events only the ones a panel needs for a result
        // (DeliveryLoggedEvents) are still queued.
        private const int MaxQueuedEvents = 10000;
        private int _eventsDroppedQueueFull;

        private Task EnqueueEvent(MatchZyEvent @event, RemoteLogTarget target, long matchId)
        {
            var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (System.Threading.Volatile.Read(ref _eventQueueDepth) >= MaxQueuedEventsBeforeLiveDrop && IsHighVolumeLiveEvent(@event))
            {
                System.Threading.Interlocked.Increment(ref _liveEventsDroppedQueueFull);
                sent.TrySetResult();
                return sent.Task;
            }
            if (System.Threading.Volatile.Read(ref _eventQueueDepth) >= MaxQueuedEvents && !DeliveryLoggedEvents.Contains(@event.EventName))
            {
                System.Threading.Interlocked.Increment(ref _eventsDroppedQueueFull);
                sent.TrySetResult();
                return sent.Task;
            }
            if (System.Threading.Interlocked.Exchange(ref _eventSenderStarted, 1) == 0)
                Task.Run(RunEventSenderAsync);
            if (_eventQueue.Writer.TryWrite(new QueuedEvent(@event, target, matchId, sent, Environment.TickCount64)))
                System.Threading.Interlocked.Increment(ref _eventQueueDepth);
            else
                sent.TrySetResult(); // queue closed (plugin unloading): drop
            return sent.Task;
        }

        // Cancelled a few seconds after Unload so a reload never leaves the old instance draining a
        // long backlog (and holding the old plugin assembly).
        private readonly CancellationTokenSource _eventSenderCts = new();

        // Receiver health. While it keeps failing, the high-volume live scorebot events (kills,
        // damage, grenades, ...) are dropped for a while instead of each waiting out its timeout,
        // so the queue cannot pile up and match events (round_end, map_result, series_end, ...) are
        // not delayed behind them.
        private int _eventFailuresInARow;
        private DateTime _dropLiveEventsUntil = DateTime.MinValue;
        private int _droppedLiveEvents;
        private const int EventFailuresBeforeBackoff = 3;
        private static readonly TimeSpan LiveEventBackoff = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan LiveEventTimeout = TimeSpan.FromSeconds(10);
        // server_shutdown is sent while the process is about to exit; keep the lifecycle events short.
        private static readonly TimeSpan LifecycleEventTimeout = TimeSpan.FromSeconds(3);

        // The scorebot's per-action events (legacy classes ending in LiveEvent, and their Get5-format
        // counterparts starting with Get5) are many per round and only useful in real time;
        // everything else, pauses included, is a match event that must arrive.
        // The events a panel needs to record a result. Their delivery is logged (success too), so a
        // missing result can be traced in the server log instead of only in the panel's.
        private static readonly HashSet<string> DeliveryLoggedEvents = new(StringComparer.Ordinal)
        {
            "series_start", "going_live", "map_result", "series_end", "demo_upload_ended", "server_shutdown",
        };

        // A delivery-logged match event that hit a transient failure (no connection, 5xx, 408, 429) is
        // sent again before the sender moves on, so one receiver hiccup no longer loses a map result
        // and the queue order is kept. Other 4xx means the receiver rejected the event itself, and a
        // retry would get the same answer. A timeout is not retried: the receiver may already have
        // processed the POST (a duplicate map_result / series_end), it was only slow to answer.
        // Lifecycle events are left out: server_shutdown is sent while the process is exiting and
        // cannot wait.
        private static readonly TimeSpan[] MatchEventRetryDelays = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5) };
        // No retry starts later than this after the first attempt, so a slow receiver cannot hold
        // the queue (and every event behind it) for minutes.
        private static readonly TimeSpan MatchEventRetryBudget = TimeSpan.FromSeconds(30);

        private static bool RetriesOnFailure(MatchZyEvent e) =>
            DeliveryLoggedEvents.Contains(e.EventName) && e is not ServerLifecycleEvent;

        private static bool IsHighVolumeLiveEvent(MatchZyEvent e)
        {
            string name = e.GetType().Name;
            bool live = name.EndsWith("LiveEvent", StringComparison.Ordinal) || name.StartsWith("Get5", StringComparison.Ordinal);
            // Pauses, connects, disconnects and round starts (G5API cleans up a restore on round_start) must arrive.
            return live && e is not MatchPausedLiveEvent && e is not MatchUnpausedLiveEvent && e is not Get5MatchPauseEvent
                && e is not Get5PlayerConnectEvent && e is not Get5PlayerDisconnectEvent && e is not RoundStartLiveEvent
                // One per round, and the only place the per-round player stats are sent.
                && e is not RoundStatsLiveEvent;
        }

        private async Task RunEventSenderAsync()
        {
            var token = _eventSenderCts.Token;
            try
            {
                await foreach (var item in _eventQueue.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    System.Threading.Interlocked.Decrement(ref _eventQueueDepth);
                    try
                    {
                        int queueFullDrops = System.Threading.Interlocked.Exchange(ref _liveEventsDroppedQueueFull, 0);
                        if (queueFullDrops > 0)
                            Log($"[SendEventAsync] Remote log is too slow: {queueFullDrops} live event(s) dropped with {MaxQueuedEventsBeforeLiveDrop}+ events waiting (match events are still sent).");
                        int hardCapDrops = System.Threading.Interlocked.Exchange(ref _eventsDroppedQueueFull, 0);
                        if (hardCapDrops > 0)
                            Log($"[SendEventAsync] Remote log is not keeping up: {hardCapDrops} event(s) dropped with {MaxQueuedEvents}+ events waiting (result events are still sent).");
                        bool live = IsHighVolumeLiveEvent(item.Event);
                        if (live && DateTime.UtcNow < _dropLiveEventsUntil)
                        {
                            _droppedLiveEvents++;
                            continue;
                        }
                        long nowMs = Environment.TickCount64;
                        if (live && nowMs - item.EnqueuedMs > MaxLiveEventAgeMs)
                        {
                            _liveEventsDroppedStale++;
                            continue;
                        }
                        if (_liveEventsDroppedStale > 0 && nowMs - _lastStaleDropLogMs > 30_000)
                        {
                            Log($"[SendEventAsync] Remote log is too slow: {_liveEventsDroppedStale} live event(s) dropped after waiting more than {MaxLiveEventAgeMs / 1000} s in the queue (match events are still sent).");
                            _liveEventsDroppedStale = 0;
                            _lastStaleDropLogMs = nowMs;
                        }
                        TimeSpan? timeout = live ? LiveEventTimeout
                            : item.Event is ServerLifecycleEvent ? LifecycleEventTimeout : null;
                        var retryClock = System.Diagnostics.Stopwatch.StartNew();
                        var (ok, retryable) = await SendEventCoreAsync(item.Event, item.Target, item.MatchId, timeout, token).ConfigureAwait(false);
                        if (!ok && retryable && RetriesOnFailure(item.Event))
                        {
                            for (int attempt = 0; attempt < MatchEventRetryDelays.Length && !ok && retryable; attempt++)
                            {
                                if (retryClock.Elapsed + MatchEventRetryDelays[attempt] > MatchEventRetryBudget)
                                {
                                    Log($"[SendEventAsync] Giving up on {item.Event.EventName}: retry budget of {MatchEventRetryBudget.TotalSeconds:0} s used up.");
                                    break;
                                }
                                Log($"[SendEventAsync] Retrying {item.Event.EventName} in {MatchEventRetryDelays[attempt].TotalSeconds:0} s (attempt {attempt + 2}/{MatchEventRetryDelays.Length + 1}).");
                                await Task.Delay(MatchEventRetryDelays[attempt], token).ConfigureAwait(false);
                                (ok, retryable) = await SendEventCoreAsync(item.Event, item.Target, item.MatchId, timeout, token).ConfigureAwait(false);
                            }
                        }
                        if (ok)
                        {
                            if (_droppedLiveEvents > 0)
                                Log($"[SendEventAsync] Remote log reachable again; {_droppedLiveEvents} live event(s) were dropped while it was not.");
                            _eventFailuresInARow = 0;
                            _droppedLiveEvents = 0;
                        }
                        else if (++_eventFailuresInARow >= EventFailuresBeforeBackoff)
                        {
                            _dropLiveEventsUntil = DateTime.UtcNow + LiveEventBackoff;
                            Log($"[SendEventAsync] {_eventFailuresInARow} failed sends in a row; dropping live events for {LiveEventBackoff.TotalSeconds:0} s (match events are still sent).");
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw; // unloading: leave the loop
                    }
                    catch (Exception ex)
                    {
                        // Never let one event stop the sender: everything after it would be lost.
                        try { Log($"[SendEventAsync] Sender error: {ex.Message}"); } catch { }
                    }
                    finally
                    {
                        item.Sent.TrySetResult();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Plugin unloading.
            }
        }

        // Called from Unload: stop accepting events, let the sender finish what is queued for a few
        // seconds, then stop it.
        private void CloseEventQueue()
        {
            _eventQueue.Writer.TryComplete();
            try { _eventSenderCts.CancelAfter(TimeSpan.FromSeconds(5)); } catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// Fire-and-forget send. Call it on the game thread: the target URL and match id are read
        /// here, and the event is queued in the order it happened.
        /// </summary>
        public void PublishEvent(MatchZyEvent @event)
        {
            if (UseGet5Events)
                @event = ToGet5Event(@event);
            EnqueueEvent(@event, CurrentRemoteLogTarget(), liveMatchId);
        }

        /// <summary>Queues an event; the task completes once it has been sent (or has failed).</summary>
        public Task SendEventAsync(MatchZyEvent @event, RemoteLogTarget? target = null)
        {
            return EnqueueEvent(@event, target ?? CurrentRemoteLogTarget(), liveMatchId);
        }

        // Ok: the event was delivered or there was nothing to send; false when the receiver failed or
        // timed out (feeds the live-event backoff in RunEventSenderAsync). Retryable: the request never
        // reached the receiver (connection error) or it answered 5xx / 408 / 429, so the same request
        // may succeed later without being processed twice.
        private async Task<(bool Ok, bool Retryable)> SendEventCoreAsync(MatchZyEvent @event, RemoteLogTarget target, long currentMatchId, TimeSpan? timeout, CancellationToken shutdown)
        {
            try
            {
                long eventMatchId = @event is MatchZyMatchEvent matchEvent ? matchEvent.MatchId : currentMatchId;
                bool logDelivery = DeliveryLoggedEvents.Contains(@event.EventName);

                if (string.IsNullOrEmpty(target.Url))
                {
                    // A panel that never got series_end or map_result can be told why.
                    if (logDelivery && eventMatchId != -1)
                        Log($"[SendEventAsync] {@event.EventName} (match {eventMatchId}) not sent: no remote log URL is set.");
                    return (true, false);
                }

                // Never send match events with an invalid matchId. Server lifecycle events
                // (server_ready, map_change, server_shutdown) are not about a match.
                if (eventMatchId == -1 && @event is not ServerLifecycleEvent)
                {
                    // A result event dropped here (the matchid allocation failed, e.g. the database
                    // was unreachable) is otherwise invisible: say so, once per event.
                    if (logDelivery)
                        Log($"[SendEventAsync] {@event.EventName} not sent: the match has no valid matchid (-1).");
                    return (true, false);
                }

                string json = JsonSerializer.Serialize(@event, @event.GetType());
                using var request = new HttpRequestMessage(HttpMethod.Post, target.Url);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");

                if (!string.IsNullOrEmpty(target.HeaderKey) && !string.IsNullOrEmpty(target.HeaderValue))
                {
                    request.Headers.TryAddWithoutValidation(target.HeaderKey, target.HeaderValue);
                }

                if (!string.IsNullOrEmpty(target.AuthKey) && !string.IsNullOrEmpty(target.AuthValue))
                {
                    request.Headers.TryAddWithoutValidation(target.AuthKey, target.AuthValue);
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                if (timeout.HasValue)
                    cts.CancelAfter(timeout.Value);
                using var response = await _sharedHttpClient.SendAsync(request, cts.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    Log($"[SendEventAsync] {@event.EventName} (match {eventMatchId}) to {RedactUrl(target.Url)} failed: {(int)response.StatusCode} {response.StatusCode}");
                    int status = (int)response.StatusCode;
                    return (false, status >= 500 || status == 408 || status == 429);
                }
                if (logDelivery)
                    Log($"[SendEventAsync] {@event.EventName} (match {eventMatchId}) delivered to {RedactUrl(target.Url)}: {(int)response.StatusCode}");
                return (true, false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException)
            {
                // Not retryable: the POST may have arrived and been processed.
                Log($"[SendEventAsync] Request timed out for {@event.EventName}");
                return (false, false);
            }
            catch (HttpRequestException e)
            {
                // DNS failure or connection refused: the request never reached the receiver, which may
                // be back in a moment. A connection that broke after the request was sent (response
                // ended, unknown) may have been processed, so it is not sent again.
                bool notSent = e.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError
                    or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError;
                Log($"[SendEventAsync] {@event.EventName} network error ({e.HttpRequestError}): {e.Message}");
                return (false, notSent);
            }
            catch (Exception e)
            {
                Log($"[SendEventAsync FATAL] An error occurred: {e.Message}");
                return (false, false);
            }
        }
    }
}
