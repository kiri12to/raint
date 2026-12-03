package main

import (
	"os"
	"path/filepath"
	"syscall"
	"time"
)

func lockGallery(dir string) (func(), error) {
	f, err := os.OpenFile(filepath.Join(dir, ".write-lock"), os.O_CREATE|os.O_RDWR, 0600)
	if err != nil {
		return nil, err
	}
	for i := 0; i < 30; i++ {
		err = syscall.Flock(int(f.Fd()), syscall.LOCK_EX|syscall.LOCK_NB)
		if err == nil {
			return func() { _ = f.Close() }, nil
		}
		if err != syscall.EWOULDBLOCK {
			break
		}
		time.Sleep(40 * time.Millisecond)
	}
	_ = f.Close()
	return nil, err
}
