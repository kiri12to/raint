package main

import (
	"archive/zip"
	"bytes"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestGalleryDeleteChecksRevisionAndPreservesBackup(t *testing.T) {
	directory := t.TempDir()
	server := &service{directory: directory, token: "test-pairing"}
	const filename = "test.raint"
	const path = "/v1/project?file=" + filename
	var archive bytes.Buffer
	zipper := zip.NewWriter(&archive)
	manifest, err := zipper.Create("manifest.json")
	if err != nil {
		t.Fatal(err)
	}
	if _, err = manifest.Write([]byte(`{"format":"raint","version":1,"width":1,"height":1,"title":"Test sketch","layers":[{}]}`)); err != nil {
		t.Fatal(err)
	}
	if err = zipper.Close(); err != nil {
		t.Fatal(err)
	}
	data := archive.Bytes()
	if err = os.WriteFile(filepath.Join(directory, filename), data, 0600); err != nil {
		t.Fatal(err)
	}

	check := func(method, url, rev, token string, want int) {
		t.Helper()
		request := httptest.NewRequest(method, url, bytes.NewReader(data))
		request.Header.Set("Authorization", "Bearer "+token)
		request.Header.Set("X-Raint-Revision", rev)
		response := httptest.NewRecorder()
		server.ServeHTTP(response, request)
		if response.Code != want {
			t.Fatalf("%s %s status %d, want %d: %s", method, url, response.Code, want, response.Body.String())
		}
		if url == "/v1/projects" && strings.Contains(response.Body.String(), filename) {
			t.Fatal("Deleted painting appeared in the gallery")
		}
	}
	check(http.MethodDelete, path, revision(data), "wrong-key", http.StatusUnauthorized)
	check(http.MethodDelete, path, strings.Repeat("0", 64), server.token, http.StatusConflict)
	check(http.MethodGet, path, "", server.token, http.StatusOK)
	check(http.MethodDelete, path, revision(data), server.token, http.StatusNoContent)
	check(http.MethodDelete, path, revision(data), server.token, http.StatusNoContent)
	check(http.MethodGet, path, "", server.token, http.StatusGone)
	check(http.MethodPut, path, revision(data), server.token, http.StatusGone)
	check(http.MethodPut, path, "", server.token, http.StatusGone)
	check(http.MethodGet, "/v1/projects", "", server.token, http.StatusOK)
	trash := filepath.Join(directory, ".trash", filename)
	files, err := os.ReadDir(trash)
	if err != nil || len(files) != 1 {
		t.Fatalf("Missing backup: %v", err)
	}
	backup, err := os.ReadFile(filepath.Join(trash, files[0].Name()))
	if err != nil || !bytes.Equal(backup, data) {
		t.Fatalf("Original artwork backup changed: %v", err)
	}
}
