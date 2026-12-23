import { sendRedirect } from 'h3'
import { beginLogin } from '../../../utils/oidc'

export default defineEventHandler(async event => sendRedirect(event, await beginLogin(event)))
