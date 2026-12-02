import router from '@adonisjs/core/services/router'

const HomeController = () => import('#controllers/home_controller')
const TodosController = () => import('#controllers/todos_controller')
const DashboardController = () => import('#controllers/dashboard_controller')
const ComputeController = () => import('#controllers/compute_controller')

router.get('/', [HomeController, 'index'])
router.get('/todos', [TodosController, 'index'])
router.get('/todos/new', [TodosController, 'create'])
router.post('/todos', [TodosController, 'store'])
router.get('/dashboard', [DashboardController, 'index'])
router.get('/compute', [ComputeController, 'index'])
router.get('/compute/parallel', [ComputeController, 'parallel'])
