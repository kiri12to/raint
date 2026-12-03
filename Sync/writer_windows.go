package main

import (
	"path/filepath"
	"syscall"
	"time"
)

func lockGallery(dir string) (func(), error) {
	file, err := syscall.UTF16PtrFromString(filepath.Join(dir, ".write-lock"))
	if err != nil {
		return nil, err
	}
	for i := 0; i < 30; i++ {
		handle, e := syscall.CreateFile(file, syscall.GENERIC_READ|syscall.GENERIC_WRITE, 0, nil,
			syscall.OPEN_ALWAYS, syscall.FILE_ATTRIBUTE_NORMAL, 0)
		if e == nil {
			return func() { _ = syscall.CloseHandle(handle) }, nil
		}
		err = e
		if e != syscall.Errno(32) {
			break
		}
		time.Sleep(40 * time.Millisecond)
	}
	return nil, err
}
