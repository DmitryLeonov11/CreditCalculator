import {
  Alert,
  App as AntApp,
  Button,
  Drawer,
  Empty,
  Form,
  Pagination,
  Table,
  Typography,
} from 'antd'
import type { TableColumnsType } from 'antd'
import { ArrowClockwise } from '@phosphor-icons/react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useMemo, useState } from 'react'
import type {
  ApproveApplicationRequest,
  ApplicationStatus,
  EmployeeApplicationListItem,
  EmployeeApplicationsQuery,
  EmployeeApplicationSortField,
  RejectApplicationRequest,
} from '../../api/applications.types'
import { applicationsApi } from '../../api/applicationsApi'
import { getApiErrorMessage } from '../../lib/apiErrorMessage'
import { formatCurrency, formatDate, formatPercent } from '../../lib/formatters'
import AuthNavigation from '../auth/AuthNavigation'
import EmployeeApplicationDetails, {
  type Decision,
} from './EmployeeApplicationDetails'
import EmployeeFiltersCard from './EmployeeFiltersCard'
import {
  dateFilter,
  pageSize,
  type FilterFormValues,
  type FilterValues,
} from './filters'
import { statusTag } from './statusMeta'
import EmployeeDecisionModal, {
  type DecisionValues,
} from './EmployeeDecisionModal'
import './employee.css'

const defaultFilters: FilterValues = {
  sortBy: 'CreatedAt',
  descending: true,
}

export default function EmployeeCabinetPage() {
  const { message } = AntApp.useApp()
  const queryClient = useQueryClient()
  const [filters, setFilters] = useState(defaultFilters)
  const [page, setPage] = useState(1)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [decision, setDecision] = useState<Decision | null>(null)
  const [form] = Form.useForm<DecisionValues>()

  const query = useMemo<EmployeeApplicationsQuery>(
    () => ({
      page,
      pageSize,
      sortBy: filters.sortBy,
      descending: filters.descending,
      minAmount: filters.minAmount,
      maxAmount: filters.maxAmount,
      createdFrom: dateFilter(filters.createdFrom),
      createdTo: filters.createdTo
        ? `${filters.createdTo}T23:59:59.999Z`
        : undefined,
      minScore: filters.minScore,
      maxScore: filters.maxScore,
      status: filters.status,
    }),
    [filters, page],
  )

  const applicationsQuery = useQuery({
    queryKey: ['employee-applications', query],
    queryFn: ({ signal }) => applicationsApi.getEmployeePage(query, signal),
  })

  const refreshApplications = async () => {
    await queryClient.invalidateQueries({ queryKey: ['employee-applications'] })
    if (selectedId) {
      await queryClient.invalidateQueries({
        queryKey: ['employee-application', selectedId],
      })
    }
  }

  const approveMutation = useMutation({
    mutationFn: (values: ApproveApplicationRequest) =>
      applicationsApi.approveEmployeeApplication(selectedId!, values),
    onSuccess: async () => {
      setDecision(null)
      message.success('Заявка одобрена. График платежей сохранён.')
      await refreshApplications()
    },
    onError: (error) =>
      message.error(
        getApiErrorMessage(
          error,
          'Не удалось одобрить заявку. Обновите карточку и попробуйте снова.',
        ),
      ),
  })

  const rejectMutation = useMutation({
    mutationFn: (values: RejectApplicationRequest) =>
      applicationsApi.rejectEmployeeApplication(selectedId!, values),
    onSuccess: async () => {
      setDecision(null)
      message.success('Заявка отклонена.')
      await refreshApplications()
    },
    onError: (error) =>
      message.error(
        getApiErrorMessage(
          error,
          'Не удалось отклонить заявку. Обновите карточку и попробуйте снова.',
        ),
      ),
  })

  const columns: TableColumnsType<EmployeeApplicationListItem> = [
    {
      title: 'Заявка',
      key: 'application',
      render: (_, item) => (
        <div className="employee-table-product">
          <strong>{item.productName}</strong>
          <span>
            {formatDate(item.createdAt)} · {item.termMonths} мес.
          </span>
        </div>
      ),
    },
    {
      title: 'Сумма',
      dataIndex: 'amount',
      key: 'amount',
      sorter: true,
      render: (amount: number) => (
        <span className="employee-table-number">{formatCurrency(amount)}</span>
      ),
    },
    {
      title: 'Ставка',
      dataIndex: 'interestRate',
      key: 'interestRate',
      render: (rate: number) => formatPercent(rate),
    },
    {
      title: 'Скоринг',
      dataIndex: 'score',
      key: 'score',
      sorter: true,
      render: (score: number | null) =>
        score === null ? (
          <span className="employee-muted">—</span>
        ) : (
          <span className="employee-score-cell">{score}</span>
        ),
    },
    {
      title: 'Статус',
      dataIndex: 'status',
      key: 'status',
      render: (status: ApplicationStatus) => statusTag(status),
    },
    {
      title: '',
      key: 'open',
      align: 'right',
      render: (_, item) => (
        <Button type="link" onClick={() => setSelectedId(item.id)}>
          Открыть
        </Button>
      ),
    },
  ]

  const applyFilters = (values: FilterFormValues) => {
    setFilters({
      ...values,
      createdFrom: values.createdFrom?.format('YYYY-MM-DD'),
      createdTo: values.createdTo?.format('YYYY-MM-DD'),
    })
    setPage(1)
  }

  const resetFilters = () => {
    applyFilters({ sortBy: 'CreatedAt', descending: true })
    void queryClient.invalidateQueries({
      queryKey: ['employee-applications'],
    })
  }

  const openDecision = (nextDecision: Decision) => {
    if (nextDecision === 'approve' && applicationsQuery.data) {
      const currentItem = applicationsQuery.data.items.find(
        (item) => item.id === selectedId,
      )
      if (currentItem) {
        form.setFieldsValue({
          amount: currentItem.amount,
          termMonths: currentItem.termMonths,
          interestRate: currentItem.interestRate,
          comment: '',
        })
      }
    } else {
      form.resetFields()
    }
    setDecision(nextDecision)
  }

  const submitDecision = async () => {
    try {
      const values = await form.validateFields()
      if (decision === 'approve') {
        await approveMutation.mutateAsync({
          amount: values.amount,
          termMonths: values.termMonths,
          interestRate: values.interestRate,
          comment: values.comment?.trim() || null,
        })
      } else if (decision === 'reject') {
        await rejectMutation.mutateAsync({ comment: values.comment.trim() })
      }
    } catch {
      // Validation errors and API errors are displayed by Ant Design and the mutation handlers.
    }
  }

  const busy = approveMutation.isPending || rejectMutation.isPending

  return (
    <main className="employee-shell">
      <AuthNavigation />
      <header className="employee-page-header">
        <div>
          <p className="eyebrow">РАБОЧАЯ ОБЛАСТЬ · КРЕДИТНЫЙ ОТДЕЛ</p>
          <Typography.Title level={1}>Очередь заявок</Typography.Title>
          <Typography.Paragraph>
            Изучайте результаты скоринга и условия кредита, чтобы принимать
            обоснованные решения.
          </Typography.Paragraph>
        </div>
        <div className="employee-queue-counter">
          <span>Найдено заявок</span>
          <strong>{applicationsQuery.data?.totalCount ?? '—'}</strong>
        </div>
      </header>

      <EmployeeFiltersCard
        values={filters}
        onApply={applyFilters}
        onReset={resetFilters}
      />

      <section className="employee-results" aria-label="Заявки клиентов">
        {applicationsQuery.isError ? (
          <Alert
            type="error"
            showIcon
            message="Не удалось загрузить очередь заявок"
            description={getApiErrorMessage(
              applicationsQuery.error,
              'Проверьте подключение и попробуйте ещё раз.',
            )}
            action={
              <Button onClick={() => void applicationsQuery.refetch()}>
                Повторить
              </Button>
            }
          />
        ) : (
          <>
            <div className="employee-results-heading">
              <div>
                <Typography.Title level={3}>Заявки</Typography.Title>
                <Typography.Text type="secondary">
                  Страница {page} · по {pageSize} записей
                </Typography.Text>
              </div>
              <Button
                icon={<ArrowClockwise size={17} />}
                onClick={() => void applicationsQuery.refetch()}
                loading={applicationsQuery.isFetching}
              >
                Обновить
              </Button>
            </div>
            <div className="employee-table-wrap">
              <Table<EmployeeApplicationListItem>
                rowKey="id"
                columns={columns}
                dataSource={applicationsQuery.data?.items ?? []}
                loading={applicationsQuery.isPending}
                pagination={false}
                onChange={(_, __, sorter) => {
                  const activeSorter = Array.isArray(sorter)
                    ? sorter[0]
                    : sorter
                  if (!activeSorter?.order) return
                  const sortBy: EmployeeApplicationSortField =
                    activeSorter.field === 'amount'
                      ? 'Amount'
                      : activeSorter.field === 'score'
                        ? 'Score'
                        : 'CreatedAt'
                  setFilters({
                    ...filters,
                    sortBy,
                    descending: activeSorter.order === 'descend',
                  })
                  setPage(1)
                }}
                locale={{
                  emptyText: (
                    <Empty description="По заданным условиям заявок нет" />
                  ),
                }}
                scroll={{ x: 680 }}
              />
            </div>
            <div className="employee-pagination">
              <Typography.Text type="secondary">
                {applicationsQuery.data?.totalCount ?? 0} заявок в выборке
              </Typography.Text>
              <Pagination
                current={page}
                pageSize={pageSize}
                total={applicationsQuery.data?.totalCount ?? 0}
                showSizeChanger={false}
                showLessItems
                onChange={setPage}
              />
            </div>
          </>
        )}
      </section>

      <Drawer
        className="employee-drawer"
        title="Карточка заявки"
        open={selectedId !== null}
        onClose={() => setSelectedId(null)}
        width={720}
        destroyOnClose
        footer={null}
      >
        {selectedId && (
          <EmployeeApplicationDetails
            applicationId={selectedId}
            onDecision={openDecision}
          />
        )}
      </Drawer>

      <EmployeeDecisionModal
        decision={decision}
        form={form}
        busy={busy}
        onCancel={() => setDecision(null)}
        onOk={() => void submitDecision()}
      />
    </main>
  )
}
