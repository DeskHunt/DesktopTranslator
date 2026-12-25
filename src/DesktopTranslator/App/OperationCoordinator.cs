using System;
using System.Threading;

namespace DesktopTranslator
{
    public sealed class OperationToken
    {
        public long Id { get; private set; }
        public CancellationToken Token { get; private set; }
        internal CancellationTokenSource Source { get; private set; }

        internal OperationToken(long id, CancellationTokenSource source)
        {
            Id = id;
            Source = source;
            Token = source.Token;
        }
    }

    public sealed class OperationCoordinator
    {
        private readonly object _gate = new object();
        private OperationToken _current;
        private long _nextId;

        public bool IsBusy
        {
            get { lock (_gate) return _current != null && !_current.Token.IsCancellationRequested; }
        }

        public OperationToken Begin(bool cancelCurrent)
        {
            OperationToken previous = null;
            OperationToken created;
            lock (_gate)
            {
                if (_current != null)
                {
                    if (!_current.Token.IsCancellationRequested)
                    {
                        if (!cancelCurrent) return null;
                        previous = _current;
                    }
                    _current = null;
                }
                created = new OperationToken(++_nextId, new CancellationTokenSource());
                _current = created;
            }
            if (previous != null) SafeCancel(previous);
            return created;
        }

        public bool IsCurrent(OperationToken token)
        {
            if (token == null) return false;
            lock (_gate) return ReferenceEquals(_current, token) && !token.Token.IsCancellationRequested;
        }

        public void Complete(OperationToken token)
        {
            if (token == null) return;
            lock (_gate)
            {
                if (ReferenceEquals(_current, token)) _current = null;
            }
            AppLog.Debug("Operation completed: id=" + token.Id);
        }

        public void Cancel(OperationToken token)
        {
            if (token == null) return;
            OperationToken toCancel = null;
            lock (_gate)
            {
                if (ReferenceEquals(_current, token))
                {
                    _current = null;
                    toCancel = token;
                }
            }
            if (toCancel != null) SafeCancel(toCancel);
        }

        public void CancelCurrent()
        {
            OperationToken toCancel;
            lock (_gate)
            {
                toCancel = _current;
                _current = null;
            }
            if (toCancel != null) SafeCancel(toCancel);
        }

        private static void SafeCancel(OperationToken token)
        {
            try { token.Source.Cancel(); } catch { }
        }
    }
}
