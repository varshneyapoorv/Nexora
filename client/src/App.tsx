import { Link, Route, Routes } from "react-router-dom";

import { Layout } from "@/components/layout/Layout";
import { Button } from "@/components/ui/button";
import { RequireRole } from "@/features/auth/RequireRole";
import { LoginPage } from "@/features/auth/LoginPage";
import { RegisterPage } from "@/features/auth/RegisterPage";
import { CatalogPage } from "@/features/courses/CatalogPage";
import { CoursePage } from "@/features/courses/CoursePage";
import { HomePage } from "@/features/courses/HomePage";
import { WatchPage } from "@/features/player/WatchPage";
import { MyCoursesPage } from "@/features/student-dashboard/MyCoursesPage";
import { ChatPage } from "@/features/chat/ChatPage";
import { EducatorCoursesPage } from "@/features/educator-dashboard/EducatorCoursesPage";
import { CourseEditorPage } from "@/features/educator-dashboard/CourseEditorPage";
import { EarningsPage } from "@/features/educator-dashboard/EarningsPage";
import { AdminEducatorsPage } from "@/features/admin/AdminEducatorsPage";
import { AdminRevenuePage } from "@/features/admin/AdminRevenuePage";
import { AdminUsersPage } from "@/features/admin/AdminUsersPage";

function NotFound() {
  return (
    <div className="mx-auto flex max-w-2xl flex-col items-center gap-4 px-4 py-24 text-center">
      <h1 className="text-3xl font-bold">Page not found</h1>
      <Button asChild variant="outline">
        <Link to="/">Back to home</Link>
      </Button>
    </div>
  );
}

export default function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<HomePage />} />
        <Route path="courses" element={<CatalogPage />} />
        <Route path="courses/:slug" element={<CoursePage />} />
        <Route path="learn/:courseId" element={<WatchPage />} />
        <Route path="my-courses" element={<MyCoursesPage />} />
        <Route path="messages" element={<ChatPage />} />
        <Route path="login" element={<LoginPage />} />
        <Route path="register" element={<RegisterPage />} />

        {/* Educator dashboard (role-gated; server re-enforces) */}
        <Route path="teach" element={<RequireRole roles={["Educator", "Admin"]}><EducatorCoursesPage /></RequireRole>} />
        <Route path="teach/courses/:courseId" element={<RequireRole roles={["Educator", "Admin"]}><CourseEditorPage /></RequireRole>} />
        <Route path="teach/earnings" element={<RequireRole roles={["Educator", "Admin"]}><EarningsPage /></RequireRole>} />

        {/* Admin dashboard */}
        <Route path="admin" element={<RequireRole roles={["Admin"]}><AdminEducatorsPage /></RequireRole>} />
        <Route path="admin/revenue" element={<RequireRole roles={["Admin"]}><AdminRevenuePage /></RequireRole>} />
        <Route path="admin/users" element={<RequireRole roles={["Admin"]}><AdminUsersPage /></RequireRole>} />

        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}
