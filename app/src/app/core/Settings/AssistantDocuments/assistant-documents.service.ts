import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

/** One document as the API lists it: details only (no text, no embeddings). */
export interface AssistantDocument {
  documentId: string;
  documentKey: string;
  title: string;
  language: string;
  sections: number;
  updatedAt: string;
}

export interface ImportDocumentRequest {
  propertyId: number;
  documentKey: string;
  title: string;
  language: string;
  content: string;
}

export interface ImportDocumentResult {
  status: string;
  message: string;
  documentId: string | null;
  chunks: number;
  embedded: number;
  reused: number;
  removed: number;
}

export interface DocumentDownload {
  fileName: string;
  content: string;
  /** True when the uploaded file was not kept and the text was put together from the stored sections. */
  rebuilt: boolean;
}

/** The hotel documents the assistant answers from. The API checks access on every call. */
@Injectable({ providedIn: 'root' })
export class AssistantDocumentsService {
  private http = inject(HttpClient);
  private url = `${environment.apiUrl}/Documents`;

  list(propertyId: number): Observable<AssistantDocument[]> {
    return this.http.get<AssistantDocument[]>(this.url, { params: new HttpParams().set('propertyId', propertyId) });
  }

  import(request: ImportDocumentRequest): Observable<ImportDocumentResult> {
    return this.http.post<ImportDocumentResult>(`${this.url}/Import`, request);
  }

  download(documentId: string): Observable<DocumentDownload> {
    return this.http.get<DocumentDownload>(`${this.url}/${encodeURIComponent(documentId)}/Download`);
  }

  delete(documentId: string): Observable<{ message: string }> {
    return this.http.delete<{ message: string }>(`${this.url}/${encodeURIComponent(documentId)}`);
  }
}
