import { useState, useCallback } from "react";
import { useDropzone } from "react-dropzone";
import {
  Box,
  Card,
  CardContent,
  Typography,
  Button,
  CircularProgress,
  Alert,
  useTheme,
} from "@mui/material";
import UploadFileIcon from "@mui/icons-material/UploadFile";
import CheckCircleOutlineIcon from "@mui/icons-material/CheckCircleOutline";
import { isAxiosError } from "axios";
import { importCsv } from "../api/expenses";

const DEFAULT_IMPORT_ERROR =
  "Failed to import file. Make sure it is a valid CSV.";

/**
 * Turns an import failure into text for the error alert. The API answers with
 * either a plain string (e.g. "File must be a CSV.") or a ProblemDetails object
 * ({ title, detail }), which can't be rendered directly.
 */
function getImportErrorMessage(err: unknown): string {
  if (isAxiosError(err)) {
    const data: unknown = err.response?.data;

    if (typeof data === "string" && data.trim()) return data;

    if (data && typeof data === "object") {
      const { detail, title } = data as { detail?: unknown; title?: unknown };
      if (typeof detail === "string" && detail.trim()) return detail;
      if (typeof title === "string" && title.trim()) return title;
    }
  }

  if (err instanceof Error && err.message) return err.message;

  return DEFAULT_IMPORT_ERROR;
}

interface Props {
  onImportSuccess: () => void;
}

export default function ImportCard({ onImportSuccess }: Props) {
  const theme = useTheme();
  const [loading, setLoading] = useState(false);
  const [result, setResult] = useState<{ imported: number } | null>(null);
  const [error, setError] = useState<string | null>(null);

  const onDrop = useCallback(
    async (acceptedFiles: File[]) => {
      const file = acceptedFiles[0];
      if (!file) return;

      setLoading(true);
      setError(null);
      setResult(null);

      try {
        const data = await importCsv(file);
        setResult(data);
        onImportSuccess();
      } catch (err: unknown) {
        console.error("Import error:", err);
        setError(getImportErrorMessage(err));
      } finally {
        setLoading(false);
      }
    },
    [onImportSuccess],
  );

  const { getRootProps, getInputProps, isDragActive } = useDropzone({
    onDrop,
    accept: { "text/csv": [".csv"] },
    multiple: false,
    disabled: loading,
  });

  return (
    <Card>
      <CardContent sx={{ p: 3 }}>
        <Typography variant="h6" fontWeight={600} mb={2}>
          Import Bank Statement
        </Typography>

        <Box
          {...getRootProps()}
          sx={{
            border: `2px dashed`,
            borderColor: isDragActive
              ? theme.palette.primary.main
              : theme.palette.divider,
            borderRadius: 2,
            p: 4,
            textAlign: "center",
            cursor: loading ? "not-allowed" : "pointer",
            backgroundColor: isDragActive
              ? `${theme.palette.primary.main}11`
              : "transparent",
            transition: "all 0.2s ease",
            "&:hover": {
              borderColor: theme.palette.primary.main,
              backgroundColor: `${theme.palette.primary.main}11`,
            },
          }}
        >
          <input {...getInputProps()} />

          {loading ? (
            <CircularProgress size={36} />
          ) : result ? (
            <Box
              display="flex"
              flexDirection="column"
              alignItems="center"
              gap={1}
            >
              <CheckCircleOutlineIcon
                sx={{ fontSize: 36, color: theme.palette.secondary.main }}
              />
              <Typography variant="body1" fontWeight={600} color="secondary">
                {result.imported} transactions imported
              </Typography>
              <Typography variant="body2" color="text.secondary">
                Drop another file to import more
              </Typography>
            </Box>
          ) : (
            <Box
              display="flex"
              flexDirection="column"
              alignItems="center"
              gap={1}
            >
              <UploadFileIcon
                sx={{ fontSize: 36, color: theme.palette.text.secondary }}
              />
              <Typography variant="body1" fontWeight={500}>
                {isDragActive
                  ? "Drop your CSV here"
                  : "Drag & drop your CSV here"}
              </Typography>
              <Typography variant="body2" color="text.secondary">
                or
              </Typography>
              <Button variant="outlined" size="small" component="span">
                Browse File
              </Button>
            </Box>
          )}
        </Box>

        {error && (
          <Alert severity="error" sx={{ mt: 2 }}>
            {error}
          </Alert>
        )}
      </CardContent>
    </Card>
  );
}
