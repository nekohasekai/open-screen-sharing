package libsharing

import (
	"context"
	"errors"
	"io/fs"
	"net"
	"time"

	E "github.com/sagernet/sing/common/exceptions"

	"github.com/nekohasekai/open-screen-sharing/internal/rfb/filecopy"
)

const (
	FileErrorNone        int32 = 0
	FileErrorCancelled   int32 = 1
	FileErrorNotAllowed  int32 = 2
	FileErrorNotFound    int32 = 3
	FileErrorNotWritable int32 = 4
	FileErrorDiskFull    int32 = 5
	FileErrorPermission  int32 = 6
	FileErrorLocal       int32 = 7
	FileErrorConnection  int32 = 8
	FileErrorFailed      int32 = 9
	FileErrorObserveOnly int32 = 10
	FileErrorUnsupported int32 = 11
	defaultUploadFolder        = "~/Desktop"
)

func classifyFileError(err error) int32 {
	var remote *filecopy.RemoteError
	var source *filecopy.SourceError
	var pathError *fs.PathError
	switch {
	case err == nil:
		return FileErrorNone
	case E.IsMulti(err, filecopy.ErrCanceled, context.Canceled):
		return FileErrorCancelled
	case errors.Is(err, filecopy.ErrObserveOnly):
		return FileErrorObserveOnly
	case errors.Is(err, filecopy.ErrUnsupported):
		return FileErrorUnsupported
	case errors.As(err, &remote):
		switch remote.Status {
		case filecopy.RemoteStatusNotAllowed:
			return FileErrorNotAllowed
		case filecopy.RemoteStatusNotFound:
			return FileErrorNotFound
		case filecopy.RemoteStatusNotWritable:
			return FileErrorNotWritable
		case filecopy.RemoteStatusDiskFull:
			return FileErrorDiskFull
		}
		return FileErrorFailed
	case errors.As(err, &source):
		switch {
		case errors.Is(err, fs.ErrNotExist):
			return FileErrorNotFound
		case errors.Is(err, fs.ErrPermission):
			return FileErrorPermission
		}
		return FileErrorFailed
	case errors.As(err, &pathError):
		return FileErrorLocal
	case errors.Is(err, net.ErrClosed):
		return FileErrorConnection
	}
	var networkError net.Error
	if errors.As(err, &networkError) {
		return FileErrorConnection
	}
	return FileErrorFailed
}

func (s *Session) UploadFile(localPath string, remoteFolder string) (int64, error) {
	client, err := s.connected()
	if err != nil {
		return 0, err
	}
	if remoteFolder == "" {
		remoteFolder = defaultUploadFolder
	}
	return s.startTransfer(client.FileCopy().Upload(context.Background(), filecopy.PathSource(localPath), remoteFolder, s.fileProgress))
}

func (s *Session) DownloadFile(remotePath string, localFolder string) (int64, error) {
	client, err := s.connected()
	if err != nil {
		return 0, err
	}
	return s.startTransfer(client.FileCopy().Download(context.Background(), remotePath, localFolder, s.fileProgress))
}

func (s *Session) CancelTransfer(id int64) {
	client, err := s.connected()
	if err == nil {
		client.FileCopy().Cancel(uint32(id))
	}
}

const downloadFilesIdleTimeout = 30 * time.Second

func (s *Session) DownloadFiles(remotePaths []string, localFolder string) error {
	client, err := s.connected()
	if err != nil {
		return err
	}
	ctx, cancel := context.WithCancelCause(context.Background())
	defer cancel(nil)
	idle := time.AfterFunc(downloadFilesIdleTimeout, func() {
		cancel(E.New("no data for ", downloadFilesIdleTimeout))
	})
	defer idle.Stop()
	for _, source := range remotePaths {
		var transfer *filecopy.Transfer
		transfer, err = client.FileCopy().Download(ctx, source, localFolder, func(filecopy.Progress) {
			idle.Reset(downloadFilesIdleTimeout)
		})
		if err == nil {
			_, err = transfer.Wait(context.Background())
		}
		if err != nil {
			return E.Cause(E.Errors(context.Cause(ctx), err), "download ", source)
		}
	}
	return nil
}

func (s *Session) fileProgress(progress filecopy.Progress) {
	s.handler.OnFileTransferProgress(int64(progress.TransferID), progress.Transferred, progress.Total)
}

func (s *Session) startTransfer(transfer *filecopy.Transfer, err error) (int64, error) {
	if err != nil {
		return 0, err
	}
	id := int64(transfer.ID())
	go func() {
		result, waitErr := transfer.Wait(context.Background())
		message := ""
		if waitErr != nil {
			message = waitErr.Error()
		}
		s.handler.OnFileTransferFinished(id, result.Name, classifyFileError(waitErr), message)
	}()
	return id, nil
}
